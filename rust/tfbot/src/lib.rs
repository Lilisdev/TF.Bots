//! Write a TowerFall bot in Rust: the `tfbot-abi/1` of a `.tfbot` version 2 (docs/tfbot-v2.md), compiled to `wasm32-unknown-unknown`.
//!
//! A brain implements [`Brain`]; `tfbot::brain!(MyBrain);` makes the module's exports. The host (TF.Bots, in C#) gives it a view of
//! every frame, lets it think when it has time, and plays the inputs of its last plan, one a frame: the brain keeps a list of the
//! inputs to come, the host never waits for it. The view is already late by the bot's declared reaction time.
//!
//! No standard library, no allocator, no clock, no randomness, no files but the `.tfbot`'s own: the same views and the same
//! number of steps give the same plans, in the game and in training.
#![no_std]

pub mod records;
pub use records::*;

#[cfg(all(target_arch = "wasm32", not(test)))]
#[panic_handler]
fn panic(_: &core::panic::PanicInfo) -> ! {
    // A panic is a trap: the host stops this brain for the match, its last plan is played out.
    core::arch::wasm32::unreachable()
}

/// A bot's brain.
pub trait Brain: Sized {
    /// Once a match; an error is a negative code, and the bot is not seated.
    fn start(m: &Match) -> Result<Self, i32>;
    /// Every frame, cheap: the view is kept by the kit and given again to [`Brain::think`].
    fn observe(&mut self, _view: &View) {}
    /// When the host has time, up to `steps` units of work (the brain chooses what a unit is). `fresh`: this view was not thought on yet.
    /// A new plan replaces the running one from its first frame.
    fn think(&mut self, view: &View, fresh: bool, steps: i32) -> Option<Plan>;
}

/// Sqrt, correctly rounded as everywhere (`f32.sqrt`).
#[inline]
pub fn sqrt(v: f32) -> f32 {
    #[cfg(target_arch = "wasm32")]
    {
        // core::arch::wasm32::f32_sqrt is not stable yet in Rust 1.95, nor is inline assembly on wasm32: C's sqrtf, which
        // compiler_builtins gives on this target and LLVM turns into f32.sqrt. Both are correctly rounded, so the same bits.
        extern "C" {
            fn sqrtf(x: f32) -> f32;
        }
        unsafe { sqrtf(v) }
    }
    #[cfg(not(target_arch = "wasm32"))]
    {
        // Newton on the bits is not exact: only the wasm32 build is a brain.
        let mut x = if v > 1.0 { v } else { 1.0 };
        for _ in 0..40 {
            x = 0.5 * (x + v / x);
        }
        x
    }
}

#[inline]
pub fn abs(v: f32) -> f32 {
    f32::from_bits(v.to_bits() & 0x7fff_ffff)
}

/// What `brain!` keeps: the brain, the buffers the host writes into, the last view and the plan given back.
pub struct Host<T> {
    pub brain: Option<T>,
    heap: Heap,
    used: usize,
    view: (usize, usize),
    fresh: bool,
    plan: PlanRecord,
}

#[repr(C, align(8))]
struct Heap([u8; 1 << 15]);

impl<T: Brain> Host<T> {
    pub const fn new() -> Self {
        Host { brain: None, heap: Heap([0; 1 << 15]), used: 0, view: (0, 0), fresh: false, plan: PlanRecord::EMPTY }
    }

    pub fn alloc(&mut self, n: i32) -> i32 {
        if n < 0 {
            return -1;
        }
        let size = ((n as usize) + 7) & !7;
        if size > self.heap.0.len() - self.used {
            return -1;
        }
        let at = self.heap.0.as_ptr() as usize + self.used;
        self.used += size;
        at as i32
    }

    /// The host's bytes, where `alloc` gave them; nothing outside the heap is read.
    fn bytes(&self, at: i32, n: i32) -> Option<&[u8]> {
        let base = self.heap.0.as_ptr() as usize;
        let (at, n) = (at as u32 as usize, n as u32 as usize);
        if at < base || at + n > base + self.used {
            return None;
        }
        Some(&self.heap.0[at - base..at - base + n])
    }

    pub fn init(&mut self, at: i32, n: i32) -> i32 {
        let Some(m) = self.bytes(at, n).and_then(Match::read) else { return -1 };
        match T::start(&m) {
            Ok(b) => {
                self.brain = Some(b);
                0
            }
            Err(e) => e.min(-1),
        }
    }

    pub fn observe(&mut self, at: i32, n: i32) {
        self.view = (at as u32 as usize, n as u32 as usize);
        let Some(bytes) = self.bytes(at, n) else { self.fresh = false; return };
        // SAFETY of the copy of the slice: the heap lives as long as the module.
        let view = View::read(unsafe { core::slice::from_raw_parts(bytes.as_ptr(), bytes.len()) });
        self.fresh = view.is_some();
        if let (Some(v), Some(b)) = (view, self.brain.as_mut()) {
            b.observe(&v);
        }
    }

    pub fn think(&mut self, steps: i32) -> i32 {
        let Some(bytes) = self.bytes(self.view.0 as i32, self.view.1 as i32) else { return 0 };
        let Some(view) = View::read(unsafe { core::slice::from_raw_parts(bytes.as_ptr(), bytes.len()) }) else { return 0 };
        let fresh = self.fresh;
        self.fresh = false;
        let Some(b) = self.brain.as_mut() else { return 0 };
        match b.think(&view, fresh, steps) {
            Some(p) => {
                self.plan = p.record();
                1
            }
            None => 0,
        }
    }

    pub fn plan(&self) -> i32 {
        &self.plan as *const PlanRecord as usize as i32
    }
}

/// The exports of `tfbot-abi/1` for a [`Brain`]: `tfbot::brain!(Nova);`, once, in the bot's crate (`crate-type = ["cdylib"]`).
#[macro_export]
macro_rules! brain {
    ($t:ty) => {
        static mut __TFBOT_HOST: $crate::Host<$t> = $crate::Host::new();
        fn __tfbot_host() -> &'static mut $crate::Host<$t> {
            // One thread: the host calls one export at a time.
            unsafe { &mut *core::ptr::addr_of_mut!(__TFBOT_HOST) }
        }
        #[no_mangle]
        pub extern "C" fn tfbot_alloc(n: i32) -> i32 { __tfbot_host().alloc(n) }
        #[no_mangle]
        pub extern "C" fn tfbot_init(at: i32, n: i32) -> i32 { __tfbot_host().init(at, n) }
        #[no_mangle]
        pub extern "C" fn tfbot_observe(at: i32, n: i32) { __tfbot_host().observe(at, n) }
        #[no_mangle]
        pub extern "C" fn tfbot_think(steps: i32) -> i32 { __tfbot_host().think(steps) }
        #[no_mangle]
        pub extern "C" fn tfbot_plan() -> i32 { __tfbot_host().plan() }
    };
}
