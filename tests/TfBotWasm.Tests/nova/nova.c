// NOVA, by ebe1kenobi, as a tfbot/2 brain (docs/tfbot-v2.md). The same port as src/TfBotEngine/Nova.cs, line for line, in C:
// https://github.com/ebe1kenobi/tf-mod-fortrise-ai-nova @ 03a384738194daea86f719e532eec9db9e05ba0c
// Its author published it without a licence: this file and nova.wasm are not covered by this repository's MIT licence.
// A check of the host, not a bot that ships: it must decide as Nova.cs does, bit for bit. Built by build.sh.
typedef unsigned char u8; typedef unsigned short u16; typedef unsigned int u32; typedef unsigned long long u64;
#define EXPORT(n) __attribute__((export_name(#n))) n
#define COLS 32
#define ROWS 24
#define CELL 10
#define W 320.0f
#define H 240.0f
#define CANDIDATES 30
#define HORIZON 90
#define FAR 2147483647
#define BIG 3.40282347e+38f

static inline float root(float v) { return __builtin_sqrtf(v); }
static inline float absf(float v) { return __builtin_fabsf(v); }
static inline int sign(float v) { return v > 0 ? 1 : v < 0 ? -1 : 0; }
static inline int clampi(int v, int a, int b) { return v < a ? a : v > b ? b : v; }

// ---- .NET's Random with a seed
typedef struct { int a[56], next, nextp; } Rng;
static void seed(Rng *r, int s)
{
    int mj = 161803398 - (s < 0 ? -s : s), mk = 1, ii = 0;
    r->a[0] = 0; r->a[55] = mj;
    for (int i = 1; i < 55; i++) { if ((ii += 21) >= 55) ii -= 55; r->a[ii] = mk; mk = mj - mk; if (mk < 0) mk += FAR; mj = r->a[ii]; }
    for (int k = 1; k < 5; k++)
        for (int i = 1; i < 56; i++) { int n = i + 30; if (n >= 55) n -= 55; r->a[i] -= r->a[1 + n]; if (r->a[i] < 0) r->a[i] += FAR; }
    r->next = 0; r->nextp = 21;
}
static int below(Rng *r, int max)
{
    if (++r->next >= 56) r->next = 1;
    if (++r->nextp >= 56) r->nextp = 1;
    int v = r->a[r->next] - r->a[r->nextp];
    if (v == FAR) v--;
    if (v < 0) v += FAR;
    r->a[r->next] = v;
    return (int)(v * (1.0 / FAR) * max);
}

// ---- the photo of the level
typedef struct { float x, y; } Point;
typedef struct { Point at, speed; float radius, weight, hit; int erratic, blast; } Threat;
typedef struct { float x, y, sx, sy; int var_jump, cling, dodge, cooldown, ground, dead; } State;
typedef struct { signed char x, y; u8 jump, dodge; } Input;
static u8 solid[COLS][ROWS], deadly[COLS][ROWS];
static Threat threats[128]; static int threat_count;
static Point enemies[8], armed[8], loose[256]; static int enemy_count, armed_count, loose_count;

static float wrap(float v, float span) { while (v < 0) v += span; while (v >= span) v -= span; return v; }
static float shortest(float d, float span) { while (d > span / 2) d -= span; while (d < -span / 2) d += span; return d; }
static inline float diff_x(float a, float b) { return shortest(b - a, W); }
static inline float diff_y(float a, float b) { return shortest(b - a, H); }
static inline int col(float x) { return clampi((int)(wrap(x, W) / CELL), 0, COLS - 1); }
static inline int row(float y) { return clampi((int)(wrap(y, H) / CELL), 0, ROWS - 1); }
static inline int is_solid(float x, float y) { return solid[col(x)][row(y)]; }
static inline int is_deadly(float x, float y) { return deadly[col(x)][row(y)]; }

static void add_threat(int kind, Point at, Point speed)
{
    if (threat_count == 128) return;
    Threat *t = &threats[threat_count++]; float radius = 10, weight = 1, hit = 8;
    switch (kind)
    {
        case 2: radius = 48; weight = 4; hit = 42; break;
        case 1: radius = 30; weight = 3; hit = 26; break;
        case 4: radius = 16; weight = 2; hit = 12; break;
        case 3: case 10: radius = 14; weight = 2; break;
    }
    t->at = at; t->speed = speed; t->radius = radius; t->weight = weight; t->hit = hit; t->blast = kind == 1 || kind == 2; t->erratic = kind == 3 || kind == 10;
}

// ---- the distance map to the goal
static int distance[COLS][ROWS], built;
static u16 queue[1 << 16];   // a cell enters again each time it gets cheaper: a ring, far longer than that ever makes it
static u16 head, tail;
static inline int turn(int v, int span) { v %= span; return v < 0 ? v + span : v; }
static void step_to(int x, int y, int cost)
{
    x = turn(x, COLS); y = turn(y, ROWS);
    if (solid[x][y] || distance[x][y] <= cost) return;
    distance[x][y] = cost; queue[tail++] = (u16)(x * ROWS + y);
}
static int nearest_free(int *x, int *y)
{
    for (int r = 1; r < 6; r++) for (int dx = -r; dx <= r; dx++) for (int dy = -r; dy <= r; dy++)
    {
        int a = turn(*x + dx, COLS), b = turn(*y + dy, ROWS);
        if (!solid[a][b]) { *x = a; *y = b; return 1; }
    }
    return 0;
}
static void build(Point goal)
{
    built = 1;
    for (int x = 0; x < COLS; x++) for (int y = 0; y < ROWS; y++) distance[x][y] = FAR;
    int x = turn((int)(goal.x / CELL), COLS), y = turn((int)(goal.y / CELL), ROWS);
    if (solid[x][y] && !nearest_free(&x, &y)) return;
    distance[x][y] = 0; head = tail = 0; queue[tail++] = (u16)(x * ROWS + y);
    while (head != tail)
    {
        int at = queue[head++], ax = at / ROWS, ay = at % ROWS, here = distance[ax][ay];
        step_to(ax - 1, ay, here + 1); step_to(ax + 1, ay, here + 1); step_to(ax, ay - 1, here + 1); step_to(ax, ay + 1, here + 4);
    }
}
static float cost_at(float x, float y)
{
    if (!built) return 0;
    int d = distance[turn((int)(x / CELL), COLS)][turn((int)(y / CELL), ROWS)];
    return d == FAR ? 500.0f : (float)d;
}

// ---- Nova's physics
static inline float approach(float v, float target, float by)
{
    if (v < target) { v += by; return v < target ? v : target; }
    v -= by; return v > target ? v : target;
}
static void step(State *s, Input in)
{
    if (s->dead) return;
    if (s->dodge > 0) { s->dodge--; s->cooldown = 25; s->sx *= 0.85f; s->sy *= 0.85f; }
    else
    {
        if (s->cooldown > 0) s->cooldown--;
        if (in.dodge && s->cooldown == 0)
        {
            int dx = in.x, dy = in.y;
            if (dx == 0 && dy == 0) { dx = sign(s->sx); if (dx == 0) dx = 1; }
            float len = root((float)(dx * dx + dy * dy));
            s->sx = dx / len * 5.5f; s->sy = dy / len * 5.5f; s->dodge = 20; s->var_jump = 0;
        }
    }
    if (s->dodge == 0)
    {
        if (in.x == 0) s->sx = approach(s->sx, 0, s->ground ? 0.2f : 0.14f);
        else if (absf(s->sx) > 1.5f && sign(s->sx) == in.x) s->sx = approach(s->sx, 1.5f * in.x, 0.03f);
        else { float accel = s->ground ? 0.15f : 0.1f; if (s->cooldown > 0) accel *= 0.8f; s->sx = approach(s->sx, 1.5f * in.x, accel); }
        if (in.jump && (s->ground || s->cling != 0))
        {
            if (s->ground) { s->sy = -3.2f; s->sx += 0.5f * in.x; } else { s->sy = -3.2f; s->sx = -s->cling * 2.0f; }
            s->var_jump = 12; s->ground = 0; s->cling = 0;
        }
        if (!s->ground)
        {
            float g = s->sy <= 1 && in.jump && s->var_jump > 0 ? 0.15f : 0.3f, terminal = 2.8f;
            if (in.x != 0 && is_solid(s->x + in.x * 5.0f, s->y)) { terminal = 1.6f; s->cling = in.x; } else s->cling = 0;
            s->sy = approach(s->sy, terminal, g);
        }
        if (s->var_jump > 0) s->var_jump--;
    }
    int way = sign(s->sx); float left = absf(s->sx);
    while (left > 0)
    {
        float move = left < 1 ? left : 1; left -= move; float next = s->x + move * way;
        if (is_solid(next + way * 4.0f, s->y)) { s->sx = 0; break; }
        s->x = wrap(next, W);
    }
    way = sign(s->sy); left = absf(s->sy);
    while (left > 0)
    {
        float move = left < 1 ? left : 1; left -= move; float next = s->y + move * way;
        if (is_solid(s->x, next + way * 5.0f)) { s->sy = 0; break; }
        s->y = wrap(next, H);
    }
    s->ground = is_solid(s->x, s->y + 5.0f + 1.0f) && s->sy >= 0;
    if (s->ground) { s->sy = 0; s->cling = 0; }
    if (is_deadly(s->x, s->y)) s->dead = 1;
}

// ---- the search
static Rng plan_rng, shot_rng;
static Input drawn[HORIZON], best[HORIZON];

static int incoming(const State *s, Point *toward)
{
    float closest = BIG; toward->x = toward->y = 0;
    for (int a = 0; a < threat_count; a++)
    {
        const Threat *t = &threats[a];
        if (t->erratic || t->blast) continue;
        for (int f = 0; f < HORIZON; f++)
        {
            float dx = diff_x(s->x, t->at.x + t->speed.x * f), dy = diff_y(s->y, t->at.y + t->speed.y * f), d = root(dx * dx + dy * dy);
            if (d < closest) { closest = d; toward->x = diff_x(s->x, t->at.x); toward->y = diff_y(s->y, t->at.y); }
        }
    }
    return closest < 24 && (toward->x != 0 || toward->y != 0);
}
static void sample(const State *s, Point goal, int index, int threatened, Point toward)
{
    int to = sign(diff_x(s->x, goal.x)); if (to == 0) to = 1;
    if (index == 0)
    {
        int up = goal.y < s->y - 8;
        for (int f = 0; f < HORIZON; f++) drawn[f] = (Input){ (signed char)to, 0, up && f < 14, 0 };
        return;
    }
    if (threatened && index <= 2)
    {
        int into = index == 1, dx = absf(toward.x) > 6 ? sign(toward.x) : 0, dy = absf(toward.y) > 6 ? sign(toward.y) : 0;
        if (!into) { int swap = dx; dx = -dy; dy = swap; }
        if (dx == 0 && dy == 0) dx = into ? 1 : -1;
        for (int f = 0; f < HORIZON; f++) drawn[f] = (Input){ (signed char)(f < 20 ? dx : to), (signed char)(f < 20 ? dy : 0), 0, f == 0 };
        return;
    }
    int x = to, y = 0, hold = 0, jump = 0, dodge;
    for (int f = 0; f < HORIZON; f++)
    {
        if (hold <= 0)
        {
            hold = below(&plan_rng, 14) + 4;
            int r = below(&plan_rng, 100); x = r < 60 ? to : r < 80 ? -to : 0;
            y = below(&plan_rng, 100) < 25 ? (below(&plan_rng, 2) == 0 ? -1 : 1) : 0;
            jump = below(&plan_rng, 100) < 45; dodge = below(&plan_rng, 100) < 20;
        }
        else dodge = 0;
        hold--;
        drawn[f] = (Input){ (signed char)x, (signed char)y, (u8)jump, (u8)dodge };
    }
}
static float standing(const State *s)
{
    float penalty = 0, bonus = 0;
    for (int e = 0; e < enemy_count; e++)
    {
        float dx = diff_x(s->x, enemies[e].x), dy = diff_y(s->y, enemies[e].y), side = absf(dx), above = absf(dy);
        if (side > 24 || above < 8 || above > 64) continue;
        float weight = (24 - side) / 24 * (64 - above) / 64;
        if (dy < 0) { float v = -220 * weight; if (v < penalty) penalty = v; } else { float v = 90 * weight; if (v > bonus) bonus = v; }
    }
    return penalty < 0 ? penalty : bonus;
}
static float simulate(State s, Point goal, int danger, int catching)
{
    float score = 0, closest = BIG; u64 caught = 0;
    for (int f = 0; f < HORIZON; f++)
    {
        step(&s, drawn[f]);
        if (s.dead) return -10000.0f + f * 10.0f;
        float dx = diff_x(s.x, goal.x), dy = diff_y(s.y, goal.y), d = cost_at(s.x, s.y) * 8 + root(dx * dx + dy * dy) * 0.25f;
        if (d < closest) closest = d;
        for (int a = 0; a < threat_count; a++)
        {
            if (a < 64 && (caught & (1ull << a))) continue;
            const Threat *t = &threats[a];
            float x = t->erratic ? t->at.x : t->at.x + t->speed.x * f, y = t->erratic ? t->at.y : t->at.y + t->speed.y * f;
            float ax = diff_x(s.x, x), ay = diff_y(s.y, y), near = root(ax * ax + ay * ay);
            if (!t->erratic && near < t->hit + (s.dodge > 0 ? 4.0f : 0.0f))
            {
                if (s.dodge > 0 && !t->blast) { score += catching ? 900.0f : 300.0f; if (a < 64) caught |= 1ull << a; continue; }
                return -8000.0f + f * 10.0f;
            }
            if (s.dodge > 0 && !t->blast) continue;
            if (near < t->radius) score -= (t->radius - near) * t->weight * (danger ? 40.0f : 12.0f);
        }
        if (is_deadly(s.x, s.y + 5.0f + 4.0f) || is_deadly(s.x + 6, s.y) || is_deadly(s.x - 6, s.y)) score -= 400;
    }
    score -= closest * 3; score += standing(&s);
    if (s.ground) score += 30;
    return score + absf(s.sx) * 2;
}

// ---- Nova's decision
static int has_plan, played, shot_wait, scavenging;
static Point nearest(const State *s, const Point *p, int n)
{
    Point b = p[0]; float least = BIG;
    for (int i = 0; i < n; i++) { float dx = diff_x(s->x, p[i].x), dy = diff_y(s->y, p[i].y), d = dx * dx + dy * dy; if (d < least) { least = d; b = p[i]; } }
    return b;
}
static void consider(const State *s, Point at, float weight, Point *b, float *least)
{
    float dx = diff_x(s->x, at.x), dy = diff_y(s->y, at.y), cost = root(dx * dx + dy * dy) * weight;
    if (cost < *least) { *least = cost; *b = at; }
}
static Point choose_goal(int arrows, const State *s)
{
    Point b = { s->x, s->y }; float least = BIG;
    scavenging = arrows == 0;
    if (!scavenging) return enemy_count > 0 ? nearest(s, enemies, enemy_count) : b;
    if (loose_count > 0) consider(s, nearest(s, loose, loose_count), 0.7f, &b, &least);
    if (armed_count > 0) consider(s, nearest(s, armed, armed_count), 1, &b, &least);
    if (enemy_count > 0) { Point over = nearest(s, enemies, enemy_count); over.y -= 22; consider(s, over, 1.2f, &b, &least); }
    return b;
}
static int under_fire(const State *s)
{
    for (int a = 0; a < threat_count; a++)
    {
        const Threat *t = &threats[a]; float dx = diff_x(s->x, t->at.x), dy = diff_y(s->y, t->at.y), range = 70 + t->radius * 2;
        if (dx * dx + dy * dy > range * range) continue;
        if (t->weight < 2 && !t->erratic && dx * t->speed.x + dy * t->speed.y > 0) continue;
        return 1;
    }
    return 0;
}
static int aim(int arrows, const State *s, int *x, int *y)
{
    if (shot_wait > 0) { shot_wait--; return 0; }
    if (arrows == 0 || enemy_count == 0) return 0;
    Point t = nearest(s, enemies, enemy_count); float dx = diff_x(s->x, t.x), dy = diff_y(s->y, t.y), d = root(dx * dx + dy * dy);
    if (d > 160) return 0;
    int steps = (int)(d / 6);
    for (int i = 1; i <= steps; i++) { float k = i / (float)steps; if (is_solid(s->x + dx * k, s->y + dy * k)) return 0; }
    *x = absf(dx) > 12 ? sign(dx) : 0; *y = absf(dy) > 12 ? sign(dy) : 0;
    shot_wait = 24 + below(&shot_rng, 18);
    return 1;
}

// ---- tfbot-abi/1
static u8 still[COLS][ROWS];   // the level's own tiles
static u8 heap[1 << 15] __attribute__((aligned(8))); static u32 used;
static const u8 *view; static int seat, round_now = -1, fresh;
static struct { int version, first, count, until, urgent; signed char x, y; u8 buttons, zero; u16 aim, none; } made;

int EXPORT(tfbot_alloc)(int n) { u32 at = used, size = ((u32)n + 7) & ~7u; if (size > sizeof heap - at) return -1; used += size; return (int)(heap + at); }
int EXPORT(tfbot_init)(const int *match, int n)
{
    if (n < 48 || match[0] != 1) return -1;
    seat = match[1]; seed(&shot_rng, seat * 7919 + 13); seed(&plan_rng, seat * 104729 + 7);
    return 0;
}
void EXPORT(tfbot_observe)(const u8 *at, int n) { view = at; fresh = n >= 48 && *(const int *)at == 1; }

int EXPORT(tfbot_think)(int steps)
{
    if (!fresh || steps < 1) return 0;
    fresh = 0;
    const int *h = (const int *)view; const float *hf = (const float *)view;
    if (h[2] != round_now) { round_now = h[2]; has_plan = 0; shot_wait = 0; }
    const u8 *archers = view + 48, *arrows = archers + h[7] * 64, *boxes = arrows + h[8] * 32, *tiles = boxes + h[9] * 32;
    if (h[10] == COLS * ROWS) for (int y = 0; y < ROWS; y++) for (int x = 0; x < COLS; x++) still[x][y] = tiles[y * COLS + x] == 1;
    for (int x = 0; x < COLS; x++)
    {
        float cx = x * CELL + 5.0f; u8 dead = h[6] && (cx < hf[4] || cx >= W - hf[5]);
        for (int y = 0; y < ROWS; y++) deadly[x][y] = dead;
    }
    // The tiles, then every other block where it is now: a cell is solid when its middle is in it.
    for (int x = 0; x < COLS; x++) for (int y = 0; y < ROWS; y++) solid[x][y] = still[x][y];
    for (int i = 0; i < h[9]; i++)
    {
        const int *b = (const int *)(boxes + i * 32); const float *f = (const float *)b;
        if (b[0] != 1 && b[0] != 3) continue;
        for (int x = 0; x < COLS; x++) for (int y = 0; y < ROWS; y++)
        {
            float cx = x * CELL + 5.0f, cy = y * CELL + 5.0f;
            if (cx >= f[2] && cx < f[4] && cy >= f[3] && cy < f[5]) solid[x][y] = 1;
        }
    }
    const int *me = 0; enemy_count = armed_count = threat_count = loose_count = 0;
    for (int i = 0; i < h[7]; i++) if (((const int *)(archers + i * 64))[0] == seat) me = (const int *)(archers + i * 64);
    if (!me || me[6] == 4) return 0;
    for (int i = 0; i < h[7]; i++)
    {
        const int *a = (const int *)(archers + i * 64); const float *f = (const float *)a;
        if (a == me || a[6] == 4 || a[1] == me[1]) continue;
        Point at = { f[2], f[3] }; enemies[enemy_count++] = at; if (a[9] > 0) armed[armed_count++] = at;
    }
    for (int i = 0; i < h[8]; i++)
    {
        const int *a = (const int *)(arrows + i * 32); const float *f = (const float *)a; Point at = { f[2], f[3] }, speed = { f[4], f[5] }, still = { 0, 0 };
        if (!a[6] || a[7] >= 0) add_threat(a[0], at, a[6] ? still : speed);
    }
    for (int i = 0; i < h[9]; i++)
    {
        const int *b = (const int *)(boxes + i * 32); const float *f = (const float *)b;
        // Only arrows lying there (2 x 2 px at most), as Nova: not those out of a chest.
        if (b[0] == 9 && f[4] - f[2] <= 2 && b[1] != 6 && b[1] != 3 && b[1] != 4) loose[loose_count++] = (Point){ (f[2] + f[4]) / 2, (f[3] + f[5]) / 2 };
    }

    // Frames before the next dodge: while dodging, those of the dodge, then 25 of rest.
    const float *mf = (const float *)me; State s = { mf[2], mf[3], mf[4], mf[5], 0, 0, 0, 0, me[8] & 1, 0 };
    if (me[6] == 3) s.dodge = me[10] - 25 > 1 ? me[10] - 25 : 1;
    s.cooldown = me[10] > 0 ? 25 : 0;
    Point goal = choose_goal(me[9], &s), toward; int danger = under_fire(&s);
    if (!has_plan || played >= 6 || danger)
    {
        build(goal);
        float top = 0; int threatened = incoming(&s, &toward);
        for (int i = 0; i < CANDIDATES; i++)
        {
            sample(&s, goal, i, threatened, toward);
            float score = simulate(s, goal, danger, scavenging);
            if (i == 0 || score > top) { top = score; for (int f = 0; f < HORIZON; f++) best[f] = drawn[f]; }
        }
        has_plan = 1; played = 0;
    }
    Input in = best[played++]; int x = in.x, y = in.y, shoot = aim(me[9], &s, &x, &y);
    static const u8 turns[3][3] = { { 160, 192, 224 }, { 128, 0, 0 }, { 96, 64, 32 } };   // [y + 1][x + 1], 256ths, 64 down
    made.version = 1; made.first = h[1]; made.count = 1; made.until = h[1] + 1; made.urgent = danger;
    made.x = (signed char)x; made.y = (signed char)y; made.buttons = (u8)((in.jump ? 1 | 8 : 0) | (shoot ? 2 : 0) | (in.dodge ? 4 | 16 : 0));
    made.aim = x || y ? turns[y + 1][x + 1] : 65535;
    return 1;
}
const void *EXPORT(tfbot_plan)(void) { return &made; }
