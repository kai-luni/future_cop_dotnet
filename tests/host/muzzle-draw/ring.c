#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "game/types.h"

extern u8 ringRecord[];
extern void draw_list(void *, s32 *) __asm__("func_8006E988");
extern void tick(void *, s32) __asm__("func_8006D770");
extern void init_fade(void *) __asm__("func_8006E720");

static s32 camera[34];
s32 *gCamera __asm__("D_8009F9E4") = camera;
u8 *gPrimPoolNext __asm__("D_8009F9F0");
u8 *gPrimPoolEnd __asm__("D_8009FA28");
u32 gGreyTexpageAdd __asm__("D_8009F9B8") = 0x13E;
s32 gTexpageBaseTable[6] __asm__("D_800A8E80") = { [5] = 0x3F68009A };
s32 gSceneFrameCounter __asm__("D_8009FA50");
static u32 pool[128][13];
static s32 placement[12];

s32 *resolve(s32, u16, s8, s32, void *, void *) __asm__("func_8003D9F8");
s32 *resolve(s32 unused, u16 flags, s8 type, s32 mask, void *parent, void *mat)
{
    assert(!parent);
    return placement;
}

s32 distance(s32 *) __asm__("func_8001A100");
s32 distance(s32 *p) { assert(p[0] == 0 && p[1] == 0); return p[2]; }
void load_rotation(s32 *) __asm__("func_80010820");
void load_rotation(s32 *m) { assert(m == camera + 10); }
void transform(s32 *, s32 *, s32) __asm__("func_8001006C");
void transform(s32 *src, s32 *dst, s32 count)
{
    if (count == 1) memcpy(dst, src, 3 * sizeof(*src));
    else memcpy(dst, src, 9 * sizeof(*src));
}
void load_matrix(s32 *) __asm__("func_80010750");
void load_matrix(s32 *m) { assert(m[0] == 0x10000 && m[7] == -0x10000); }

typedef struct { u32 xy; s16 z, pad; } Projected;
void project(s16 (*)[4], Projected *, s32 *, s32) __asm__("func_8001047C");
void project(s16 (*p)[4], Projected *v, s32 *clip, s32 n)
{
    // Face-on fixture: H=512, Z=1024, X maps right and Z maps down.
    clip[0] = clip[1] = 0;
    for (int i = 0; i < n; i++) {
        assert(p[i][1] == 0);
        v[i].xy = (u16)(160 + (p[i][0] >> 1)) | ((u32)(u16)(120 + (p[i][2] >> 1)) << 16);
        v[i].z = 1024;
    }
}

void shaded(void) __asm__("func_8006CB58");
void ground(void) __asm__("func_8006D520");
void rotate(void) __asm__("func_800188D0");
void shaded(void) { assert(!"unexpected mesh"); }
void ground(void) { assert(!"unexpected ground marker"); }
void rotate(void) { assert(!"unexpected spin"); }

// Packed native-pointer views of the original node; swap the overlapping sub/parent
// views between tick and draw. All other fields retain their original ordering.
static u8 node[0xA0 + 2 * (sizeof(void *) - 4)];
static u8 *field(int offset)
{
    return node + offset + (sizeof(void *) - 4) * (1 + (offset >= 0x28));
}
static void put16(int offset, u16 value) { memcpy(field(offset), &value, 2); }
static u16 source16(int offset) { u16 v; memcpy(&v, ringRecord + offset, 2); return v; }
static void set_sub(void *sub) { memcpy(field(0x20), &sub, sizeof(sub)); }

static void init_ring(u16 extra_flags)
{
    memset(node, 0, sizeof(node));
    // gSpawnDomeMeshEffect field mapping (motion and allocation are out of scope).
    put16(0x12, source16(0x4C));
    s16 sectors = (s16)source16(0x40) / 8 * 8;
    put16(0x64, sectors < 8 ? 8 : sectors);
    put16(0x68, source16(0x34));
    put16(0x6A, source16(0x36));
    put16(0x6E, source16(0x38));
    put16(0x70, source16(0x3A));
    put16(0x74, 5);
    put16(0x76, 20);
    put16(0x7A, 0xE2);
    put16(0x7E, 0xE2);
    put16(0x80, 32);
    put16(0x82, 25);
    put16(0x84, 5);
    put16(0x86, source16(0x48));
    memcpy(field(0x89), ringRecord + 0x42, 3);
    memcpy(field(0x8D), ringRecord + 0x45, 3);
    put16(0x98, source16(0x52) | extra_flags);
    set_sub(ringRecord);
    // The fade initializer has no list link field; shift its view for native pointers.
    init_fade(node + sizeof(void *) - 4);
}

static void emit(const char *scenario, int dt, int textured)
{
    if (dt) tick(node, dt);
    assert(!(*field(0x0F) & 1));
    void *sub = NULL;
    memcpy(field(0x20), &sub, sizeof(sub));
    s32 origin[3] = {0, 0, 0};
    memset(pool, 0, sizeof(pool));
    gPrimPoolNext = (u8 *)pool;
    gPrimPoolEnd = (u8 *)(pool + sizeof(pool)/sizeof(pool[0]));
    draw_list(node, origin);
    assert(gPrimPoolNext > (u8 *)pool && gPrimPoolNext < gPrimPoolEnd);

    for (u32 (*p)[13] = pool; (u8 *)p < gPrimPoolNext; p++) {
        const int words = textured ? 10 : 13;
        assert(((*p)[0] >> 24) == (u32)(words - 1));
        printf("%s %06x", scenario, (*p)[0] & 0xFFFFFF);
        for (int i = 1; i < words; i++) printf(" %08x", (*p)[i]);
        putchar('\n');
    }
    set_sub(ringRecord);
}

int main(void)
{
    placement[0] = placement[5] = 0x10000;
    placement[7] = -0x10000;
    placement[11] = 1024 << 4;
    init_ring(0);
    emit("ring-retail-start", 0, 0);
    emit("ring-retail-tick", 5, 0);

    // Retail CONFT is untextured; enable C's atlas branch without replacing its geometry.
    init_ring(0x11);
    put16(0x6E, 0x7FFF); // Isolate atlas wrapping from the retail lifetime.
    emit("ring-atlas-start", 0, 1);
    emit("ring-atlas-step", 41, 1);
    emit("ring-atlas-wrap", 60, 1);

    // Timer reload vs frame advance (gTickEffectNodes.c:120-135): from the armed 20,
    // dt 40 lands exactly on the reload (timer back to 20, two frames), dt 39 then
    // advances one frame and leaves timer 1. A 19 reload would advance two frames
    // on the second step instead.
    init_ring(0x11);
    put16(0x6E, 0x7FFF);
    emit("ring-atlas-reload-a", 40, 1);
    emit("ring-atlas-reload-b", 39, 1);
}
