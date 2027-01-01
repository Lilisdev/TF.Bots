// NOVA, by ebe1kenobi, as a tfbot/2 brain written in Rust (docs/tfbot-v2.md), line for line from tests/TfBotWasm.Tests/nova/nova.c:
// https://github.com/ebe1kenobi/tf-mod-fortrise-ai-nova @ 03a384738194daea86f719e532eec9db9e05ba0c
// Its author published it without a licence: this file is not covered by this repository's MIT licence (THIRD-PARTY.md).
// The first bot written with the Rust kit (rust/tfbot): it must decide as nova.c does, frame for frame.
#![no_std]

use tfbot::{abs, button, sqrt, Brain, Input, Match, Plan, View};

const COLS: usize = 32;
const ROWS: usize = 24;
const CELL: i32 = 10;
const W: f32 = 320.0;
const H: f32 = 240.0;
const CANDIDATES: i32 = 30;
const HORIZON: usize = 90;
const FAR: i32 = 2147483647;
const BIG: f32 = 3.40282347e+38;

#[inline]
fn sign(v: f32) -> i32 {
    if v > 0.0 { 1 } else if v < 0.0 { -1 } else { 0 }
}
#[inline]
fn clampi(v: i32, a: i32, b: i32) -> i32 {
    if v < a { a } else if v > b { b } else { v }
}

// ---- .NET's Random with a seed
struct Rng {
    a: [i32; 56],
    next: i32,
    nextp: i32,
}
impl Rng {
    const fn new() -> Rng { Rng { a: [0; 56], next: 0, nextp: 0 } }
    fn seed(&mut self, s: i32) {
        let mut mj = 161803398i32.wrapping_sub(if s < 0 { s.wrapping_neg() } else { s });
        let mut mk = 1i32;
        let mut ii = 0usize;
        self.a[0] = 0;
        self.a[55] = mj;
        for _ in 1..55 {
            ii += 21;
            if ii >= 55 { ii -= 55; }
            self.a[ii] = mk;
            mk = mj.wrapping_sub(mk);
            if mk < 0 { mk = mk.wrapping_add(FAR); }
            mj = self.a[ii];
        }
        for _ in 1..5 {
            for i in 1..56 {
                let mut n = i + 30;
                if n >= 55 { n -= 55; }
                self.a[i] = self.a[i].wrapping_sub(self.a[1 + n]);
                if self.a[i] < 0 { self.a[i] = self.a[i].wrapping_add(FAR); }
            }
        }
        self.next = 0;
        self.nextp = 21;
    }
    fn below(&mut self, max: i32) -> i32 {
        self.next += 1;
        if self.next >= 56 { self.next = 1; }
        self.nextp += 1;
        if self.nextp >= 56 { self.nextp = 1; }
        let mut v = self.a[self.next as usize].wrapping_sub(self.a[self.nextp as usize]);
        if v == FAR { v -= 1; }
        if v < 0 { v = v.wrapping_add(FAR); }
        self.a[self.next as usize] = v;
        (v as f64 * (1.0 / FAR as f64) * max as f64) as i32
    }
}

// ---- the photo of the level
#[derive(Clone, Copy, Default)]
struct Point { x: f32, y: f32 }
#[derive(Clone, Copy, Default)]
struct Threat { at: Point, speed: Point, radius: f32, weight: f32, hit: f32, erratic: bool, blast: bool }
#[derive(Clone, Copy, Default)]
struct State { x: f32, y: f32, sx: f32, sy: f32, var_jump: i32, cling: i32, dodge: i32, cooldown: i32, ground: bool, dead: bool }
#[derive(Clone, Copy, Default)]
struct In { x: i32, y: i32, jump: bool, dodge: bool }

fn wrap(mut v: f32, span: f32) -> f32 {
    while v < 0.0 { v += span; }
    while v >= span { v -= span; }
    v
}
fn shortest(mut d: f32, span: f32) -> f32 {
    while d > span / 2.0 { d -= span; }
    while d < -span / 2.0 { d += span; }
    d
}
#[inline]
fn diff_x(a: f32, b: f32) -> f32 { shortest(b - a, W) }
#[inline]
fn diff_y(a: f32, b: f32) -> f32 { shortest(b - a, H) }
#[inline]
fn col(x: f32) -> usize { clampi((wrap(x, W) / CELL as f32) as i32, 0, COLS as i32 - 1) as usize }
#[inline]
fn row(y: f32) -> usize { clampi((wrap(y, H) / CELL as f32) as i32, 0, ROWS as i32 - 1) as usize }
#[inline]
fn turn(v: i32, span: i32) -> i32 {
    let v = v % span;
    if v < 0 { v + span } else { v }
}
#[inline]
fn approach(v: f32, target: f32, by: f32) -> f32 {
    if v < target {
        let v = v + by;
        return if v < target { v } else { target };
    }
    let v = v - by;
    if v > target { v } else { target }
}

pub struct Nova {
    seat: i32,
    solid: [[bool; ROWS]; COLS],
    deadly: [[bool; ROWS]; COLS],
    still: [[bool; ROWS]; COLS],
    threats: [Threat; 128],
    threat_count: usize,
    enemies: [Point; 8],
    armed: [Point; 8],
    loose: [Point; 256],
    enemy_count: usize,
    armed_count: usize,
    loose_count: usize,
    distance: [[i32; ROWS]; COLS],
    built: bool,
    // A cell enters again each time it gets cheaper: a ring, far longer than that ever makes it.
    queue: [u16; 1 << 16],
    plan_rng: Rng,
    shot_rng: Rng,
    drawn: [In; HORIZON],
    best: [In; HORIZON],
    has_plan: bool,
    played: usize,
    shot_wait: i32,
    scavenging: bool,
    round_now: i32,
}

impl Nova {
    #[inline]
    fn is_solid(&self, x: f32, y: f32) -> bool { self.solid[col(x)][row(y)] }
    #[inline]
    fn is_deadly(&self, x: f32, y: f32) -> bool { self.deadly[col(x)][row(y)] }

    fn add_threat(&mut self, kind: i32, at: Point, speed: Point) {
        if self.threat_count == 128 { return; }
        let (mut radius, mut weight, mut hit) = (10.0f32, 1.0f32, 8.0f32);
        match kind {
            2 => { radius = 48.0; weight = 4.0; hit = 42.0; }
            1 => { radius = 30.0; weight = 3.0; hit = 26.0; }
            4 => { radius = 16.0; weight = 2.0; hit = 12.0; }
            3 | 10 => { radius = 14.0; weight = 2.0; }
            _ => {}
        }
        self.threats[self.threat_count] = Threat { at, speed, radius, weight, hit, blast: kind == 1 || kind == 2, erratic: kind == 3 || kind == 10 };
        self.threat_count += 1;
    }

    // ---- the distance map to the goal
    fn step_to(&mut self, x: i32, y: i32, cost: i32, tail: &mut u16) {
        let (x, y) = (turn(x, COLS as i32) as usize, turn(y, ROWS as i32) as usize);
        if self.solid[x][y] || self.distance[x][y] <= cost { return; }
        self.distance[x][y] = cost;
        self.queue[*tail as usize] = (x * ROWS + y) as u16;
        *tail = tail.wrapping_add(1);
    }
    fn nearest_free(&self, x: &mut i32, y: &mut i32) -> bool {
        for r in 1..6 {
            for dx in -r..=r {
                for dy in -r..=r {
                    let (a, b) = (turn(*x + dx, COLS as i32), turn(*y + dy, ROWS as i32));
                    if !self.solid[a as usize][b as usize] { *x = a; *y = b; return true; }
                }
            }
        }
        false
    }
    fn build(&mut self, goal: Point) {
        self.built = true;
        for x in 0..COLS { for y in 0..ROWS { self.distance[x][y] = FAR; } }
        let mut x = turn((goal.x / CELL as f32) as i32, COLS as i32);
        let mut y = turn((goal.y / CELL as f32) as i32, ROWS as i32);
        if self.solid[x as usize][y as usize] && !self.nearest_free(&mut x, &mut y) { return; }
        self.distance[x as usize][y as usize] = 0;
        let mut head: u16 = 0;
        let mut tail: u16 = 0;
        self.queue[tail as usize] = (x as usize * ROWS + y as usize) as u16;
        tail = tail.wrapping_add(1);
        while head != tail {
            let at = self.queue[head as usize] as i32;
            head = head.wrapping_add(1);
            let (ax, ay) = (at / ROWS as i32, at % ROWS as i32);
            let here = self.distance[ax as usize][ay as usize];
            self.step_to(ax - 1, ay, here + 1, &mut tail);
            self.step_to(ax + 1, ay, here + 1, &mut tail);
            self.step_to(ax, ay - 1, here + 1, &mut tail);
            self.step_to(ax, ay + 1, here + 4, &mut tail);
        }
    }
    fn cost_at(&self, x: f32, y: f32) -> f32 {
        if !self.built { return 0.0; }
        let d = self.distance[turn((x / CELL as f32) as i32, COLS as i32) as usize][turn((y / CELL as f32) as i32, ROWS as i32) as usize];
        if d == FAR { 500.0 } else { d as f32 }
    }

    // ---- Nova's physics
    fn step(&self, s: &mut State, i: In) {
        if s.dead { return; }
        if s.dodge > 0 {
            s.dodge -= 1;
            s.cooldown = 25;
            s.sx *= 0.85;
            s.sy *= 0.85;
        } else {
            if s.cooldown > 0 { s.cooldown -= 1; }
            if i.dodge && s.cooldown == 0 {
                let (mut dx, dy) = (i.x, i.y);
                if dx == 0 && dy == 0 {
                    dx = sign(s.sx);
                    if dx == 0 { dx = 1; }
                }
                let len = sqrt((dx * dx + dy * dy) as f32);
                s.sx = dx as f32 / len * 5.5;
                s.sy = dy as f32 / len * 5.5;
                s.dodge = 20;
                s.var_jump = 0;
            }
        }
        if s.dodge == 0 {
            if i.x == 0 {
                s.sx = approach(s.sx, 0.0, if s.ground { 0.2 } else { 0.14 });
            } else if abs(s.sx) > 1.5 && sign(s.sx) == i.x {
                s.sx = approach(s.sx, 1.5 * i.x as f32, 0.03);
            } else {
                let mut accel: f32 = if s.ground { 0.15 } else { 0.1 };
                if s.cooldown > 0 { accel *= 0.8; }
                s.sx = approach(s.sx, 1.5 * i.x as f32, accel);
            }
            if i.jump && (s.ground || s.cling != 0) {
                if s.ground {
                    s.sy = -3.2;
                    s.sx += 0.5 * i.x as f32;
                } else {
                    s.sy = -3.2;
                    s.sx = (-s.cling) as f32 * 2.0;
                }
                s.var_jump = 12;
                s.ground = false;
                s.cling = 0;
            }
            if !s.ground {
                let g: f32 = if s.sy <= 1.0 && i.jump && s.var_jump > 0 { 0.15 } else { 0.3 };
                let mut terminal: f32 = 2.8;
                if i.x != 0 && self.is_solid(s.x + i.x as f32 * 5.0, s.y) {
                    terminal = 1.6;
                    s.cling = i.x;
                } else {
                    s.cling = 0;
                }
                s.sy = approach(s.sy, terminal, g);
            }
            if s.var_jump > 0 { s.var_jump -= 1; }
        }
        let mut way = sign(s.sx);
        let mut left = abs(s.sx);
        while left > 0.0 {
            let mv = if left < 1.0 { left } else { 1.0 };
            left -= mv;
            let next = s.x + mv * way as f32;
            if self.is_solid(next + way as f32 * 4.0, s.y) { s.sx = 0.0; break; }
            s.x = wrap(next, W);
        }
        way = sign(s.sy);
        left = abs(s.sy);
        while left > 0.0 {
            let mv = if left < 1.0 { left } else { 1.0 };
            left -= mv;
            let next = s.y + mv * way as f32;
            if self.is_solid(s.x, next + way as f32 * 5.0) { s.sy = 0.0; break; }
            s.y = wrap(next, H);
        }
        s.ground = self.is_solid(s.x, s.y + 5.0 + 1.0) && s.sy >= 0.0;
        if s.ground { s.sy = 0.0; s.cling = 0; }
        if self.is_deadly(s.x, s.y) { s.dead = true; }
    }

    // ---- the search
    fn incoming(&self, s: &State, toward: &mut Point) -> bool {
        let mut closest = BIG;
        toward.x = 0.0;
        toward.y = 0.0;
        for a in 0..self.threat_count {
            let t = &self.threats[a];
            if t.erratic || t.blast { continue; }
            for f in 0..HORIZON {
                let (dx, dy) = (diff_x(s.x, t.at.x + t.speed.x * f as f32), diff_y(s.y, t.at.y + t.speed.y * f as f32));
                let d = sqrt(dx * dx + dy * dy);
                if d < closest {
                    closest = d;
                    toward.x = diff_x(s.x, t.at.x);
                    toward.y = diff_y(s.y, t.at.y);
                }
            }
        }
        closest < 24.0 && (toward.x != 0.0 || toward.y != 0.0)
    }
    fn sample(&mut self, s: &State, goal: Point, index: i32, threatened: bool, toward: Point) {
        let mut to = sign(diff_x(s.x, goal.x));
        if to == 0 { to = 1; }
        if index == 0 {
            let up = goal.y < s.y - 8.0;
            for f in 0..HORIZON { self.drawn[f] = In { x: to, y: 0, jump: up && f < 14, dodge: false }; }
            return;
        }
        if threatened && index <= 2 {
            let into = index == 1;
            let mut dx = if abs(toward.x) > 6.0 { sign(toward.x) } else { 0 };
            let mut dy = if abs(toward.y) > 6.0 { sign(toward.y) } else { 0 };
            if !into {
                let swap = dx;
                dx = -dy;
                dy = swap;
            }
            if dx == 0 && dy == 0 { dx = if into { 1 } else { -1 }; }
            for f in 0..HORIZON {
                self.drawn[f] = In { x: if f < 20 { dx } else { to }, y: if f < 20 { dy } else { 0 }, jump: false, dodge: f == 0 };
            }
            return;
        }
        let (mut x, mut y, mut hold, mut jump) = (to, 0, 0, false);
        for f in 0..HORIZON {
            let dodge;
            if hold <= 0 {
                hold = self.plan_rng.below(14) + 4;
                let r = self.plan_rng.below(100);
                x = if r < 60 { to } else if r < 80 { -to } else { 0 };
                y = if self.plan_rng.below(100) < 25 { if self.plan_rng.below(2) == 0 { -1 } else { 1 } } else { 0 };
                jump = self.plan_rng.below(100) < 45;
                dodge = self.plan_rng.below(100) < 20;
            } else {
                dodge = false;
            }
            hold -= 1;
            self.drawn[f] = In { x, y, jump, dodge };
        }
    }
    fn standing(&self, s: &State) -> f32 {
        let (mut penalty, mut bonus) = (0.0f32, 0.0f32);
        for e in 0..self.enemy_count {
            let (dx, dy) = (diff_x(s.x, self.enemies[e].x), diff_y(s.y, self.enemies[e].y));
            let (side, above) = (abs(dx), abs(dy));
            if side > 24.0 || above < 8.0 || above > 64.0 { continue; }
            let weight = (24.0 - side) / 24.0 * (64.0 - above) / 64.0;
            if dy < 0.0 {
                let v = -220.0 * weight;
                if v < penalty { penalty = v; }
            } else {
                let v = 90.0 * weight;
                if v > bonus { bonus = v; }
            }
        }
        if penalty < 0.0 { penalty } else { bonus }
    }
    fn simulate(&self, mut s: State, goal: Point, danger: bool, catching: bool) -> f32 {
        let (mut score, mut closest) = (0.0f32, BIG);
        let mut caught: u64 = 0;
        for f in 0..HORIZON {
            self.step(&mut s, self.drawn[f]);
            if s.dead { return -10000.0 + f as f32 * 10.0; }
            let (dx, dy) = (diff_x(s.x, goal.x), diff_y(s.y, goal.y));
            let d = self.cost_at(s.x, s.y) * 8.0 + sqrt(dx * dx + dy * dy) * 0.25;
            if d < closest { closest = d; }
            for a in 0..self.threat_count {
                if a < 64 && (caught & (1u64 << a)) != 0 { continue; }
                let t = &self.threats[a];
                let x = if t.erratic { t.at.x } else { t.at.x + t.speed.x * f as f32 };
                let y = if t.erratic { t.at.y } else { t.at.y + t.speed.y * f as f32 };
                let (ax, ay) = (diff_x(s.x, x), diff_y(s.y, y));
                let near = sqrt(ax * ax + ay * ay);
                if !t.erratic && near < t.hit + if s.dodge > 0 { 4.0 } else { 0.0 } {
                    if s.dodge > 0 && !t.blast {
                        score += if catching { 900.0 } else { 300.0 };
                        if a < 64 { caught |= 1u64 << a; }
                        continue;
                    }
                    return -8000.0 + f as f32 * 10.0;
                }
                if s.dodge > 0 && !t.blast { continue; }
                if near < t.radius { score -= (t.radius - near) * t.weight * if danger { 40.0 } else { 12.0 }; }
            }
            if self.is_deadly(s.x, s.y + 5.0 + 4.0) || self.is_deadly(s.x + 6.0, s.y) || self.is_deadly(s.x - 6.0, s.y) { score -= 400.0; }
        }
        score -= closest * 3.0;
        score += self.standing(&s);
        if s.ground { score += 30.0; }
        score + abs(s.sx) * 2.0
    }

    // ---- Nova's decision
    fn nearest(s: &State, p: &[Point]) -> Point {
        let mut b = p[0];
        let mut least = BIG;
        for q in p {
            let (dx, dy) = (diff_x(s.x, q.x), diff_y(s.y, q.y));
            let d = dx * dx + dy * dy;
            if d < least { least = d; b = *q; }
        }
        b
    }
    fn consider(s: &State, at: Point, weight: f32, b: &mut Point, least: &mut f32) {
        let (dx, dy) = (diff_x(s.x, at.x), diff_y(s.y, at.y));
        let cost = sqrt(dx * dx + dy * dy) * weight;
        if cost < *least { *least = cost; *b = at; }
    }
    fn choose_goal(&mut self, arrows: i32, s: &State) -> Point {
        let mut b = Point { x: s.x, y: s.y };
        let mut least = BIG;
        self.scavenging = arrows == 0;
        if !self.scavenging {
            return if self.enemy_count > 0 { Self::nearest(s, &self.enemies[..self.enemy_count]) } else { b };
        }
        if self.loose_count > 0 { Self::consider(s, Self::nearest(s, &self.loose[..self.loose_count]), 0.7, &mut b, &mut least); }
        if self.armed_count > 0 { Self::consider(s, Self::nearest(s, &self.armed[..self.armed_count]), 1.0, &mut b, &mut least); }
        if self.enemy_count > 0 {
            let mut over = Self::nearest(s, &self.enemies[..self.enemy_count]);
            over.y -= 22.0;
            Self::consider(s, over, 1.2, &mut b, &mut least);
        }
        b
    }
    fn under_fire(&self, s: &State) -> bool {
        for a in 0..self.threat_count {
            let t = &self.threats[a];
            let (dx, dy) = (diff_x(s.x, t.at.x), diff_y(s.y, t.at.y));
            let range = 70.0 + t.radius * 2.0;
            if dx * dx + dy * dy > range * range { continue; }
            if t.weight < 2.0 && !t.erratic && dx * t.speed.x + dy * t.speed.y > 0.0 { continue; }
            return true;
        }
        false
    }
    fn aim(&mut self, arrows: i32, s: &State, x: &mut i32, y: &mut i32) -> bool {
        if self.shot_wait > 0 { self.shot_wait -= 1; return false; }
        if arrows == 0 || self.enemy_count == 0 { return false; }
        let t = Self::nearest(s, &self.enemies[..self.enemy_count]);
        let (dx, dy) = (diff_x(s.x, t.x), diff_y(s.y, t.y));
        let d = sqrt(dx * dx + dy * dy);
        if d > 160.0 { return false; }
        let steps = (d / 6.0) as i32;
        for i in 1..=steps {
            let k = i as f32 / steps as f32;
            if self.is_solid(s.x + dx * k, s.y + dy * k) { return false; }
        }
        *x = if abs(dx) > 12.0 { sign(dx) } else { 0 };
        *y = if abs(dy) > 12.0 { sign(dy) } else { 0 };
        self.shot_wait = 24 + self.shot_rng.below(18);
        true
    }
}

const TURNS: [[u16; 3]; 3] = [[160, 192, 224], [128, 0, 0], [96, 64, 32]]; // [y + 1][x + 1], 256ths, 64 down

impl Brain for Nova {
    fn start(m: &Match) -> Result<Self, i32> {
        let mut n = Nova {
            seat: m.seat,
            solid: [[false; ROWS]; COLS],
            deadly: [[false; ROWS]; COLS],
            still: [[false; ROWS]; COLS],
            threats: [Threat::default(); 128],
            threat_count: 0,
            enemies: [Point::default(); 8],
            armed: [Point::default(); 8],
            loose: [Point::default(); 256],
            enemy_count: 0,
            armed_count: 0,
            loose_count: 0,
            distance: [[0; ROWS]; COLS],
            built: false,
            queue: [0; 1 << 16],
            plan_rng: Rng::new(),
            shot_rng: Rng::new(),
            drawn: [In::default(); HORIZON],
            best: [In::default(); HORIZON],
            has_plan: false,
            played: 0,
            shot_wait: 0,
            scavenging: false,
            round_now: -1,
        };
        n.shot_rng.seed(m.seat.wrapping_mul(7919).wrapping_add(13));
        n.plan_rng.seed(m.seat.wrapping_mul(104729).wrapping_add(7));
        Ok(n)
    }

    fn think(&mut self, v: &View, fresh: bool, steps: i32) -> Option<Plan> {
        if !fresh || steps < 1 { return None; }
        if v.round() != self.round_now {
            self.round_now = v.round();
            self.has_plan = false;
            self.shot_wait = 0;
        }
        if let Some(tiles) = v.tiles() {
            for y in 0..ROWS { for x in 0..COLS { self.still[x][y] = tiles[y * COLS + x] == 1; } }
        }
        let (flags, left, right) = (v.flags(), v.miasma_left(), v.miasma_right());
        for x in 0..COLS {
            let cx = (x as i32 * CELL) as f32 + 5.0;
            let dead = flags != 0 && (cx < left || cx >= W - right);
            for y in 0..ROWS { self.deadly[x][y] = dead; }
        }
        // The tiles, then every other block where it is now: a cell is solid when its middle is in it.
        self.solid = self.still;
        for k in 0..v.box_count() {
            let b = v.boxed(k);
            if b.family != 1 && b.family != 3 { continue; }
            for x in 0..COLS {
                for y in 0..ROWS {
                    let (cx, cy) = ((x as i32 * CELL) as f32 + 5.0, (y as i32 * CELL) as f32 + 5.0);
                    if cx >= b.left && cx < b.right && cy >= b.top && cy < b.bottom { self.solid[x][y] = true; }
                }
            }
        }
        self.enemy_count = 0;
        self.armed_count = 0;
        self.threat_count = 0;
        self.loose_count = 0;
        let mut me = None;
        for k in 0..v.archer_count() {
            if v.archer(k).seat == self.seat { me = Some(k); }
        }
        let mi = me?;
        let me = v.archer(mi);
        if me.state == 4 { return None; }
        for k in 0..v.archer_count() {
            let a = v.archer(k);
            if k == mi || a.state == 4 || a.team == me.team { continue; }
            let at = Point { x: a.x, y: a.y };
            self.enemies[self.enemy_count] = at;
            self.enemy_count += 1;
            if a.arrows > 0 {
                self.armed[self.armed_count] = at;
                self.armed_count += 1;
            }
        }
        for k in 0..v.arrow_count() {
            let a = v.arrow(k);
            let (at, speed) = (Point { x: a.x, y: a.y }, Point { x: a.speed_x, y: a.speed_y });
            if !a.stuck || a.blast_in >= 0 { self.add_threat(a.kind, at, if a.stuck { Point::default() } else { speed }); }
        }
        for k in 0..v.box_count() {
            let b = v.boxed(k);
            // Only arrows lying there (2 x 2 px at most), as Nova: not those out of a chest.
            if b.family == 9 && b.right - b.left <= 2.0 && b.detail != 6 && b.detail != 3 && b.detail != 4 {
                self.loose[self.loose_count] = Point { x: (b.left + b.right) / 2.0, y: (b.top + b.bottom) / 2.0 };
                self.loose_count += 1;
            }
        }

        // Frames before the next dodge: while dodging, those of the dodge, then 25 of rest.
        let mut s = State { x: me.x, y: me.y, sx: me.speed_x, sy: me.speed_y, ground: me.flags & 1 != 0, ..State::default() };
        if me.state == 3 { s.dodge = if me.dodge_in - 25 > 1 { me.dodge_in - 25 } else { 1 }; }
        s.cooldown = if me.dodge_in > 0 { 25 } else { 0 };
        let goal = self.choose_goal(me.arrows, &s);
        let mut toward = Point::default();
        let danger = self.under_fire(&s);
        if !self.has_plan || self.played >= 6 || danger {
            self.build(goal);
            let mut top = 0.0f32;
            let threatened = self.incoming(&s, &mut toward);
            for i in 0..CANDIDATES {
                self.sample(&s, goal, i, threatened, toward);
                let score = self.simulate(s, goal, danger, self.scavenging);
                if i == 0 || score > top {
                    top = score;
                    self.best = self.drawn;
                }
            }
            self.has_plan = true;
            self.played = 0;
        }
        let i = self.best[self.played];
        self.played += 1;
        let (mut x, mut y) = (i.x, i.y);
        let shoot = self.aim(me.arrows, &s, &mut x, &mut y);
        let buttons = (if i.jump { button::JUMP | button::JUMP_AGAIN } else { 0 }) | (if shoot { button::SHOOT } else { 0 }) | (if i.dodge { button::DODGE | button::DODGE_AGAIN } else { 0 });
        let aim = if x != 0 || y != 0 { TURNS[(y + 1) as usize][(x + 1) as usize] } else { tfbot::FACING };
        let mut plan = Plan::new(v.frame());
        plan.until = v.frame() + 1;
        plan.urgent = danger;
        plan.push(Input::new(x as i8, y as i8, buttons, aim));
        Some(plan)
    }
}

tfbot::brain!(Nova);
