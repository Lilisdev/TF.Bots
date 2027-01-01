//! The records of `tfbot-abi/1` (docs/tfbot-v2.md, "The records"): little-endian, 32-bit fields on 4-byte boundaries.

pub const TILES_WIDE: usize = 32;
pub const TILES_HIGH: usize = 24;
pub const TILES: usize = TILES_WIDE * TILES_HIGH;
pub const MAX_INPUTS: usize = 120;
pub const VIEW_HEADER: usize = 48;
pub const ARCHER_BYTES: usize = 64;
pub const ARROW_BYTES: usize = 32;
pub const BOX_BYTES: usize = 32;
pub const QUIVER: usize = 20;

#[inline]
fn i(b: &[u8], at: usize) -> i32 {
    i32::from_le_bytes([b[at], b[at + 1], b[at + 2], b[at + 3]])
}
#[inline]
fn f(b: &[u8], at: usize) -> f32 {
    f32::from_bits(i(b, at) as u32)
}

/// The match (`tfbot_init`).
#[derive(Clone, Copy, Debug)]
pub struct Match {
    pub seat: i32,
    pub players: i32,
    /// 0 last man standing, 1 headhunters, 2 team deathmatch, 3 Quest, 4 Dark World.
    pub mode: i32,
    pub goal: i32,
    pub tick_hz: i32,
    pub seed: i32,
    /// The team of each seat, -1 for an empty one.
    pub teams: [i32; 4],
}

impl Match {
    pub fn read(b: &[u8]) -> Option<Match> {
        if b.len() < 48 || i(b, 0) != 1 {
            return None;
        }
        Some(Match { seat: i(b, 4), players: i(b, 8), mode: i(b, 12), goal: i(b, 16), tick_hz: i(b, 20), seed: i(b, 24), teams: [i(b, 32), i(b, 36), i(b, 40), i(b, 44)] })
    }
}

/// States of an archer.
pub mod state {
    pub const NORMAL: i32 = 0;
    pub const LEDGE: i32 = 1;
    pub const DUCKING: i32 = 2;
    pub const DODGING: i32 = 3;
    pub const DEAD: i32 = 4;
    pub const OTHER: i32 = 5;
}

/// Flags of an archer.
pub mod flag {
    pub const ON_GROUND: i32 = 1;
    pub const AIMING: i32 = 2;
    pub const SHIELD: i32 = 4;
    pub const WINGS: i32 = 8;
    pub const WALL_SLIDE: i32 = 16;
}

/// Families of boxes.
pub mod family {
    pub const BLOCK: i32 = 1;
    pub const MOVING_JUMP_THROUGH: i32 = 2;
    pub const JUMP_PAD: i32 = 3;
    pub const COALS: i32 = 4;
    pub const ICE: i32 = 5;
    pub const MUD: i32 = 6;
    pub const DANGER: i32 = 7;
    pub const CHEST: i32 = 8;
    pub const ARROW: i32 = 9;
    pub const PICKUP: i32 = 10;
}

#[derive(Clone, Copy, Debug)]
pub struct Archer {
    pub seat: i32,
    pub team: i32,
    pub x: f32,
    pub y: f32,
    pub speed_x: f32,
    pub speed_y: f32,
    pub state: i32,
    pub facing: i32,
    pub flags: i32,
    pub arrows: i32,
    /// Frames before the next dodge.
    pub dodge_in: i32,
    /// The kinds of the first 20 arrows held, the next one shot first; 255 for none.
    pub quiver: [u8; QUIVER],
}

#[derive(Clone, Copy, Debug)]
pub struct Arrow {
    /// 0 normal, 1 bomb, 2 super bomb, 3 laser, 4 bramble, 5 drill, 6 bolt, 7 toy, 8 feather, 9 trigger, 10 prism.
    pub kind: i32,
    pub owner: i32,
    pub x: f32,
    pub y: f32,
    pub speed_x: f32,
    pub speed_y: f32,
    pub stuck: bool,
    /// Frames before it blasts; -1: never.
    pub blast_in: i32,
}

#[derive(Clone, Copy, Debug)]
pub struct Box {
    pub family: i32,
    pub detail: i32,
    pub left: f32,
    pub top: f32,
    pub right: f32,
    pub bottom: f32,
    pub speed_x: f32,
    pub speed_y: f32,
}

/// The view of one frame, read where the host wrote it.
#[derive(Clone, Copy)]
pub struct View<'a> {
    b: &'a [u8],
    archers: usize,
    arrows: usize,
    boxes: usize,
    tiles: usize,
}

impl<'a> View<'a> {
    /// None when it is not a view of version 1, or its parts do not fit in it.
    pub fn read(b: &'a [u8]) -> Option<View<'a>> {
        if b.len() < VIEW_HEADER || i(b, 0) != 1 {
            return None;
        }
        let count = |at: usize| usize::try_from(i(b, at)).ok();
        let (archers, arrows, boxes, tiles) = (count(28)?, count(32)?, count(36)?, count(40)?);
        let need = VIEW_HEADER + archers * ARCHER_BYTES + arrows * ARROW_BYTES + boxes * BOX_BYTES + tiles;
        if archers > 8 || arrows > 128 || boxes > 256 || (tiles != 0 && tiles != TILES) || need > b.len() {
            return None;
        }
        Some(View { b, archers, arrows, boxes, tiles })
    }

    pub fn frame(&self) -> i32 { i(self.b, 4) }
    pub fn round(&self) -> i32 { i(self.b, 8) }
    /// 0 waiting, 1 playing, 2 over.
    pub fn round_state(&self) -> i32 { i(self.b, 12) }
    pub fn miasma_left(&self) -> f32 { f(self.b, 16) }
    pub fn miasma_right(&self) -> f32 { f(self.b, 20) }
    /// 1 the miasma kills, 2 the bot sees late (it has a reaction time).
    pub fn flags(&self) -> i32 { i(self.b, 24) }
    /// Frames from this view's to the first one a plan can still change.
    pub fn lead(&self) -> i32 { i(self.b, 44) }

    pub fn archer_count(&self) -> usize { self.archers }
    pub fn arrow_count(&self) -> usize { self.arrows }
    pub fn box_count(&self) -> usize { self.boxes }

    pub fn archer(&self, k: usize) -> Archer {
        let a = VIEW_HEADER + k * ARCHER_BYTES;
        let b = self.b;
        let mut quiver = [0u8; QUIVER];
        quiver.copy_from_slice(&b[a + 44..a + 44 + QUIVER]);
        Archer {
            seat: i(b, a), team: i(b, a + 4), x: f(b, a + 8), y: f(b, a + 12), speed_x: f(b, a + 16), speed_y: f(b, a + 20),
            state: i(b, a + 24), facing: i(b, a + 28), flags: i(b, a + 32), arrows: i(b, a + 36), dodge_in: i(b, a + 40), quiver,
        }
    }

    pub fn arrow(&self, k: usize) -> Arrow {
        let a = VIEW_HEADER + self.archers * ARCHER_BYTES + k * ARROW_BYTES;
        let b = self.b;
        Arrow { kind: i(b, a), owner: i(b, a + 4), x: f(b, a + 8), y: f(b, a + 12), speed_x: f(b, a + 16), speed_y: f(b, a + 20), stuck: i(b, a + 24) != 0, blast_in: i(b, a + 28) }
    }

    pub fn boxed(&self, k: usize) -> Box {
        let a = VIEW_HEADER + self.archers * ARCHER_BYTES + self.arrows * ARROW_BYTES + k * BOX_BYTES;
        let b = self.b;
        Box { family: i(b, a), detail: i(b, a + 4), left: f(b, a + 8), top: f(b, a + 12), right: f(b, a + 16), bottom: f(b, a + 20), speed_x: f(b, a + 24), speed_y: f(b, a + 28) }
    }

    /// The level's 32 x 24 tiles of 10 px, row by row (0 empty, 1 solid, 2 jump-through), when they are sent: the first view of a
    /// level and when they change.
    pub fn tiles(&self) -> Option<&'a [u8]> {
        if self.tiles != TILES {
            return None;
        }
        let a = VIEW_HEADER + self.archers * ARCHER_BYTES + self.arrows * ARROW_BYTES + self.boxes * BOX_BYTES;
        Some(&self.b[a..a + TILES])
    }
}

/// Buttons of an input.
pub mod button {
    pub const JUMP: u8 = 1;
    pub const SHOOT: u8 = 2;
    pub const DODGE: u8 = 4;
    /// Pressed anew though already held (only with JUMP, DODGE).
    pub const JUMP_AGAIN: u8 = 8;
    pub const DODGE_AGAIN: u8 = 16;
}

/// Aim where the archer faces.
pub const FACING: u16 = 65535;

/// The input of one frame. `aim`: 256ths of a turn, 0 to the right, 64 down; [`FACING`].
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(C)]
pub struct Input {
    pub x: i8,
    pub y: i8,
    pub buttons: u8,
    zero: u8,
    pub aim: u16,
    none: u16,
}

impl Input {
    pub const NEUTRAL: Input = Input { x: 0, y: 0, buttons: 0, zero: 0, aim: FACING, none: 0 };
    pub const fn new(x: i8, y: i8, buttons: u8, aim: u16) -> Input {
        Input { x, y, buttons, zero: 0, aim, none: 0 }
    }
}

/// A plan: the inputs of the frames from `first` on, 1 to 120.
#[derive(Clone, Copy)]
pub struct Plan {
    pub first: i32,
    /// The frame until which the brain means to think before its next plan.
    pub until: i32,
    /// It wants more time now.
    pub urgent: bool,
    count: usize,
    inputs: [Input; MAX_INPUTS],
}

impl Plan {
    pub const fn new(first: i32) -> Plan {
        Plan { first, until: first, urgent: false, count: 0, inputs: [Input::NEUTRAL; MAX_INPUTS] }
    }
    /// False when it is full.
    pub fn push(&mut self, i: Input) -> bool {
        if self.count == MAX_INPUTS {
            return false;
        }
        self.inputs[self.count] = i;
        self.count += 1;
        true
    }
    pub fn len(&self) -> usize { self.count }
    pub fn is_empty(&self) -> bool { self.count == 0 }
    pub fn inputs(&self) -> &[Input] { &self.inputs[..self.count] }

    pub(crate) fn record(&self) -> PlanRecord {
        PlanRecord { version: 1, first: self.first, count: self.count as i32, until: self.until, urgent: self.urgent as i32, inputs: self.inputs }
    }
}

/// The plan as the host reads it (`tfbot_plan`).
#[repr(C)]
pub(crate) struct PlanRecord {
    version: i32,
    first: i32,
    count: i32,
    until: i32,
    urgent: i32,
    inputs: [Input; MAX_INPUTS],
}

impl PlanRecord {
    pub(crate) const EMPTY: PlanRecord = PlanRecord { version: 1, first: 0, count: 0, until: 0, urgent: 0, inputs: [Input::NEUTRAL; MAX_INPUTS] };
}
