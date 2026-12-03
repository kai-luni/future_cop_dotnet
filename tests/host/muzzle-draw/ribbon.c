#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "game/types.h"

#pragma pack(4)
typedef struct { s32 x, y, z; } Vec;
typedef struct { s32 m[9]; Vec pos; } Transform;
typedef struct { s16 x, y, z, pad; } Point;
typedef struct Particle {
    struct Particle *next;
    Vec pos;
    u16 size;
    u8 life, pad13, stage, rgb[3];
    u16 flags, pad1A;
    Point direction;
    void *light;
    u8 first, count, frame, pad;
    u16 reload, timer;
} Particle;
typedef struct { void *storage; Particle *active, *free; } Pool;
typedef struct {
    void *next;
    u8 pad04[0xE];
    u16 size;
    u8 pad14[6];
    u16 flags1A;
    void *sub;
    u8 pad20[8];
    Vec pos;
    s32 mat[9];
    u8 pad58[0xC];
    Pool pool;
    s16 scale;
    s8 mode;
    u8 rgb[3][3];
    s16 slopes[3][3];
    u16 flags;
    s16 limit, pad92, jitter, gravity, drag;
    Point direction;
} Emitter;

extern u8 mgRecord[];
extern void init_particle(Emitter *, Particle *, Vec *, s32 *) __asm__("func_800754B8");
extern void step_emitter(Emitter *, s32) __asm__("func_80075A84");
extern void draw_ribbon(u8 *, s32 *) __asm__("func_80074104");

static s32 camera[34];
void *gCamera __asm__("D_8009F9E4") = camera;
u8 *gPrimPoolNext __asm__("D_8009F9F0");
u8 *gPrimPoolEnd __asm__("D_8009FA28");
u8 header[0x30] __asm__("D_800A3548");
Point projected[42] __asm__("D_800A6418");
u8 clips[44] __asm__("D_800AB388");
s16 dx[42] __asm__("D_800A7840");
s16 dy[42] __asm__("D_800A7898");
static u32 packets[42][13];
static u8 drawEmitter[0xA0], drawParticle[0x30];
static Transform transform;
static Emitter emitter;
static Particle particle;

Transform *get_transform(void *) __asm__("func_8003D9C4");
Transform *resolve(s32, u16, s8, s32, void *, void *) __asm__("func_8003D9F8");
Transform *get_transform(void *obj) { return &transform; }
Transform *resolve(s32 a, u16 b, s8 c, s32 d, void *e, void *f) { return &transform; }
void load_rotation(void *) __asm__("func_80010820");
void load_matrix(void *) __asm__("func_80010750");
void transform_words(void *, void *, s32) __asm__("func_8001006C");
void load_rotation(void *m) {}
void load_matrix(void *m) { assert(!"unexpected view-space emitter"); }
void transform_words(void *in, void *out, s32 n) { memcpy(out, in, 12 * n); }

s32 distance(s32 *) __asm__("func_8001A100");
s32 approx_distance(s32 *) __asm__("func_80019F54");
s32 distance(s32 *p) { return p[0]; }
s32 approx_distance(s32 *p) {
    // Collinear fixture motion; stop spawning after the seed for the longer atlas tick.
    assert(p[0] == 0 && p[1] == 0);
    return p[2] < 0 ? -p[2] : p[2];
}
void project(Point *, Point *, u8 *, s32) __asm__("func_8001047C");
void project(Point *p, Point *v, u8 *clip, s32 n)
{
    // Edge-on fixture: world Z maps right, world X is constant depth.
    for (int i = 0; i < n; i++) {
        Point in = p[i];
        assert(in.x == 1024);
        v[i] = (Point){ 160 + (in.z >> 1), 120 + (-in.y >> 1), in.x, 0 };
        clip[i] = ((u16)v[i].x < 320 ? 0x40 : 0) | ((u16)v[i].y < 240 ? 0x80 : 0);
    }
}
void func_8001B148(s32 *mat, Point *source, Point *out, s32 n)
{
    assert(n == 1 && mat[0] == 65536 && mat[4] == 65536 && mat[8] == 65536);
    *out = *source;
}
s32 func_80019668(void) { assert(!"unexpected jitter"); return 0; }

#define NOOP(name, address) void name(void *) __asm__(address); void name(void *p) {}
NOOP(spawn_light, "func_800752E0")
NOOP(update_light, "func_800753D0")
NOOP(release_light, "func_80075478")
#define UNEXPECTED(name, address) s32 name(void) __asm__(address); \
    s32 name(void) { assert(!"unexpected " #name); return 0; }
UNEXPECTED(take_node, "func_8003BEF0")
UNEXPECTED(release_node, "func_8003BF1C")
UNEXPECTED(part_vertex, "func_80017668")
UNEXPECTED(mul_matrix_vector, "func_8001A81C")
UNEXPECTED(ground_height, "func_80066F78")

static s16 read16(const u8 *p) { s16 v; memcpy(&v, p, 2); return v; }
static void put16(u8 *p, s16 v) { memcpy(p, &v, 2); }
static void put32(u8 *p, u32 v) { memcpy(p, &v, 4); }

static void seed(int animated, int clamp, int wrap, int tiny)
{
    memset(&emitter, 0, sizeof(emitter));
    memset(&particle, 0, sizeof(particle));
    emitter.pos = (Vec){ 1024 << 4, 0, 4096 };
    emitter.mat[0] = emitter.mat[4] = emitter.mat[8] = 65536;
    emitter.pool.active = &particle;
    emitter.mode = animated ? -1 : (s8)mgRecord[0x41];
    emitter.size = tiny ? 4 : read16(mgRecord + 0x34);
    emitter.limit = read16(mgRecord + 0x48);
    assert(read16(mgRecord + 0x4A) == 0 && read16(mgRecord + 0x4C) == 0x800);
    emitter.direction.z = -read16(mgRecord + 0x4E); // Retail half-turn, identity owner basis.
    emitter.flags = (u16)read16(mgRecord + 0x56) | 0x8000;
    assert(emitter.flags & 2);
    s16 time[3] = { read16(mgRecord + 0x42), read16(mgRecord + 0x44), read16(mgRecord + 0x46) };
    if (wrap) {
        // Keep one moving particle in view and alive for a full atlas cycle.
        emitter.limit = 32767;
        emitter.direction.z = -128;
        time[0] = 8192;
    }
    emitter.scale = (read16(mgRecord + 0x36) << 12) / (time[0] + time[1] + time[2]);

    // gCreateEmitterObject transposes the three RGB triplets and prepares per-channel slopes.
    for (int ch = 0; ch < 3; ch++)
        for (int i = 0; i < 3; i++)
            emitter.rgb[ch][i] = mgRecord[0x38 + 3 * i + ch];
    if (clamp) {
        emitter.rgb[0][1] = emitter.rgb[0][0];
        emitter.rgb[1][1] = emitter.rgb[1][0] + 32;
    }
    for (int ch = 0; ch < 3; ch++)
        for (int i = 0; i < 3; i++)
            if (time[i] >= 16) {
                int target = i < 2 ? emitter.rgb[ch][i + 1] : 0;
                emitter.slopes[ch][i] = ((target - emitter.rgb[ch][i]) << 12) / time[i];
            }

    init_particle(&emitter, &particle, &emitter.pos, emitter.mat);
}

static void emit(const char *name, int step)
{
    step_emitter(&emitter, step);
    assert(emitter.pool.active == &particle && !particle.next);
    printf("%s state %u %u %u %u %u %u %u\n", name, particle.size,
        particle.stage, particle.frame, particle.timer, particle.rgb[0], particle.rgb[1], particle.rgb[2]);

    // Translate native list links to the original 32-bit offset view of gDrawRibbonList.
    assert((unsigned long)drawParticle <= 0xFFFFFFFFu);
    put32(drawEmitter + 0x68, (u32)(unsigned long)drawParticle);
    put16(drawEmitter + 0x12, emitter.size);
    memcpy(drawEmitter + 0x28, &emitter.pos, sizeof(Vec));
    drawEmitter[0x72] = emitter.mode;
    for (int ch = 0; ch < 3; ch++) drawEmitter[0x73 + 3*ch] = emitter.rgb[ch][0];
    put16(drawEmitter + 0x8E, emitter.flags);
    memcpy(drawParticle + 4, &particle.pos, sizeof(Vec));
    put16(drawParticle + 0x10, particle.size);
    memcpy(drawParticle + 0x15, particle.rgb, 3);
    drawParticle[0x2A] = particle.frame;

    memset(packets, 0, sizeof(packets));
    gPrimPoolNext = (u8 *)packets;
    gPrimPoolEnd = (u8 *)(packets + 42);
    s32 origin[3] = {0, 0, 0};
    draw_ribbon(drawEmitter, origin);
    assert(gPrimPoolNext == (u8 *)(packets + 1));
    u32 *p = packets[0];
    assert((p[0] >> 24) == 12);
    printf("%s packet %06x", name, p[0] & 0xFFFFFF);
    for (int i = 1; i < 13; i++) printf(" %08x", p[i]);
    putchar('\n');
}

int main(void)
{
    seed(0, 0, 0, 0);
    emit("ribbon-retail", 12);
    seed(1, 0, 0, 0);
    emit("ribbon-atlas-before", 74);
    // Keep the travel below the spawn threshold while crossing the animation boundary.
    seed(1, 0, 0, 0);
    emit("ribbon-atlas-step", 75);
    seed(1, 0, 1, 0);
    for (int i = 0; i < 3; i++) step_emitter(&emitter, 75);
    emit("ribbon-atlas-wrap", 75);
    seed(0, 1, 0, 0);
    emit("ribbon-clamp-equal", 52);

    // Texture frames 3 and 4 (D_8009B234 entries 3 and 4, gDrawRibbonList.c:343-347) drawn
    // as the chain steps through them: frame 1 -> 2 -> 3 -> 4 with the 75-tick reload.
    seed(1, 0, 1, 0);
    step_emitter(&emitter, 75);
    step_emitter(&emitter, 75);
    emit("ribbon-atlas-frame3", 1);
    step_emitter(&emitter, 75);
    emit("ribbon-atlas-frame4", 1);

    // Minimum ribbon width (gDrawRibbonList.c:293-294): a size-4 vertex at depth 1024
    // gives (4 << 9) / 1024 = 2, which the `if (width < 3) width = 3` clamp lifts to 3.
    seed(0, 0, 0, 1);
    emit("ribbon-min-width", 12);
}
