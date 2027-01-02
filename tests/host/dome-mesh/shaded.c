#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "game/types.h"

/*
 * Shaded draw path of the dome patch: gDrawAttachedModelList (func_8006E988) walking one
 * node shaped like gSpawnDomeMeshEffect builds it from the retail 0x50 record, reaching
 * gDrawShadedModel (func_8006CB58) through gScaleVertexStream (func_8006CAAC). The emitted
 * lines are the GPU packets of the primitive pool: the ordering-table entry (minimum SZ3 of
 * the face, minus 0x100) and the packet words after the tag.
 *
 * GTE fixture. func_80010820, func_8001006C, func_80010750 and func_8001047C are hardware
 * wrappers with no C shape; the model below follows the fixed-point conventions the port's
 * Gte uses (verified against tests/golden/render.vectors): R = F*M^T with elements
 * (s16)(w >> 4) and row 1 negated before the shift, TR = (Tx >> 4, -Ty >> 4, Tz >> 4),
 * mvmva sf=1 with IR saturated to s16, the RTPS quotient rounded H*65536/SZ3 with the
 * H >= 2*SZ3 overflow rule, and the clip byte of func_8001047C: bit 0 when SZ3 < 0x400
 * (the point then stays unwritten), bit 6 when x < 0x140 (gPlayerCount 1), bit 7 when
 * y < 0xF0; any FLAG 0x1C66000 saturation bit makes the byte 1.
 */

extern u8 meshRecord[];
extern void *gBuildDomePatchMesh(s16 arg0, s32 flags) __asm__("func_8006C84C");
#pragma pack(push, 4)
typedef struct {
    void *vertices;
    void *faces;
    s16 face_count;
    s16 vertex_count;
    s8 width;
    s8 height;
    u8 pad[2];
    void *unk10;
    void *unk14;
    u8 flags;
    u8 pad19[3];
} Mesh;
#pragma pack(pop)

typedef struct { s32 w[13]; } Prim;
static Prim pool[256];
Prim *gPrimPoolNext __asm__("D_8009F9F0");
Prim *gPrimPoolEnd __asm__("D_8009FA28") = pool + 256;
u32 gGreyTexpageAdd __asm__("D_8009F9B8") = 0x13E;

typedef struct { s32 pad00[10]; s32 m[9]; s32 pad4C[12]; s32 px, py, pz; } Cam;
static Cam camera = { .m = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 } };
Cam *gCamera __asm__("D_8009F9E4") = &camera;

typedef struct { s16 x, y, z; s8 a, b; } V8;
typedef struct { s16 a, b, c, pad; } Out;

static s16 R[9];
static s32 TR[3];

static void load(s32 *m)
{
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++) {
            s32 w = m[j * 3 + i];
            R[i * 3 + j] = i == 1 ? (s16)(-w >> 4) : (s16)(w >> 4);
        }
}

void load_rotation(s32 *) __asm__("func_80010820");
void load_rotation(s32 *m) { load(m); TR[0] = TR[1] = TR[2] = 0; }

void transform(s32 *, s32 *, s32) __asm__("func_8001006C");
void transform(s32 *src, s32 *dst, s32 count)
{
    for (s32 k = 0; k < count; k++, src += 3)
        for (s32 j = 0; j < 3; j++) {
            s32 mac = (R[j * 3] * (s16)(src[0] >> 4) + R[j * 3 + 1] * (s16)(src[1] >> 4)
                       + R[j * 3 + 2] * (s16)(src[2] >> 4)) >> 12;
            s16 ir = mac > 0x7FFF ? 0x7FFF : mac < -0x8000 ? -0x8000 : (s16)mac;
            dst[k * 3 + j] = j == 1 ? -(s32)ir << 4 : (s32)ir << 4;
        }
}

void load_matrix(s32 *) __asm__("func_80010750");
void load_matrix(s32 *m) { load(m); TR[0] = m[9] >> 4; TR[1] = -m[10] >> 4; TR[2] = m[11] >> 4; }

typedef struct { u32 xy; s16 z, pad; } Projected;
void project(s16 (*)[4], Projected *, u8 *, s32) __asm__("func_8001047C");
void project(s16 (*p)[4], Projected *v, u8 *clip, s32 n)
{
    for (s32 i = 0; i < n; i++) {
        s32 ir[3];
        u32 flag = 0;
        for (s32 j = 0; j < 3; j++) {
            s32 mac = (TR[j] * 4096 + R[j * 3] * p[i][0] + R[j * 3 + 1] * p[i][1]
                       + R[j * 3 + 2] * p[i][2]) >> 12;
            if (mac > 0x7FFF) { flag |= 0x1000000u >> j; mac = 0x7FFF; }
            if (mac < -0x8000) { flag |= 0x1000000u >> j; mac = -0x8000; }
            ir[j] = mac;
        }
        s32 sz = ir[2];
        if (sz > 0xFFFF) { flag |= 0x40000; sz = 0xFFFF; }
        if (sz < 0) { flag |= 0x40000; sz = 0; }
        int overflow = 0x200 >= 2 * sz;
        if (overflow) flag |= 0x20000;
        s32 q = overflow ? 0x1FFFF : (s32)(((s64)0x200 * 65536 + sz / 2) / sz);
        s64 sx = (s64)(160 << 16) + (s64)ir[0] * q, sy = (s64)(120 << 16) + (s64)ir[1] * q;
        sx >>= 16; sy >>= 16;
        if (sx > 0x3FF) { flag |= 0x4000; sx = 0x3FF; }
        if (sx < -0x400) { flag |= 0x4000; sx = -0x400; }
        if (sy > 0x3FF) { flag |= 0x2000; sy = 0x3FF; }
        if (sy < -0x400) { flag |= 0x2000; sy = -0x400; }
        if (flag & 0x01C66000u) {
            clip[i] = 1; /* the retail leaves the stale SXY2/SZ3 in place */
            continue;
        }
        v[i].xy = ((u32)(u16)sy << 16) | (u16)sx;
        v[i].z = (s16)sz;
        clip[i] = (u8)((sz < 0x400 ? 1 : 0) | (((u16)sx) < 0x140 ? 0x40 : 0) | (((u16)sy) < 0xF0 ? 0x80 : 0));
    }
}

/* The node of gDrawAttachedModelList with the field mapping of gSpawnDomeMeshEffect
 * (func_8006EB80). The unit is compiled with 4-byte packing, so the same packing here keeps
 * the pointer fields (next, parent, data9c) at the unit's offsets on the host. */
#pragma pack(push, 4)
struct Parent { u8 pad[0x34]; s32 value; };
struct Object { u8 pad[0x24]; s32 x, y, z; };
struct Node {
    struct Node *next;
    u8 pad04[0xa];
    s8 type;
    u8 flags;
    u8 pad10[2];
    s16 radius;
    u8 pad14[6];
    u16 param;
    struct Parent *parent;
    u8 pad20[0x14];
    u8 data34[0x55];
    u8 a89, a8a, a8b, a8c, a8d, a8e, a8f;
    u8 pad90[8];
    u16 flags98;
    u8 pad9a[2];
    void *data9c;
};
#pragma pack(pop)

extern void draw_list(struct Node *, s32 *) __asm__("func_8006E988");
extern void draw_flat(struct Node *, s32 *) __asm__("func_8006DC24");
void draw_flat(struct Node *node, s32 *origin) { assert(!"unexpected flat ring"); }

static struct Object placement;
struct Object *resolve(s32, u16, s8, s32, struct Parent *, void *) __asm__("func_8003D9F8");
struct Object *resolve(s32 arg, u16 param, s8 type, s32 mask, struct Parent *parent, void *data)
{
    assert(!parent && !arg);
    return &placement;
}

static u16 source16(int offset) { u16 v; memcpy(&v, meshRecord + offset, 2); return v; }

static void emit(const char *scenario, s16 step, s32 meshFlags, s32 radius, s32 x, s32 y, s32 z,
                 const s32 *basis)
{
    static struct Node node;
    memset(&node, 0, sizeof(node));
    memset(&placement, 0, sizeof(placement));
    /* gHandleDomeMeshEffect.c:74-78 builds the mesh from flags98; the node carries the record. */
    node.data9c = gBuildDomePatchMesh(step, meshFlags);
    assert(node.data9c);
    node.type = 0x5C;
    node.radius = (s16)radius;
    node.param = source16(0x32);
    memcpy(&node.a89, meshRecord + 0x42, 3);
    memcpy(&node.a8d, meshRecord + 0x45, 3);
    node.flags98 = source16(0x52);
    /* gResolveNodeTransform's object: position relative to the camera, basis for mesh flag 8. */
    placement.x = x; placement.y = y; placement.z = z;
    if (basis) memcpy(placement.pad, basis, 9 * sizeof(s32));
    s32 origin[3] = { 0, 0, 0 };

    memset(pool, 0, sizeof(pool));
    gPrimPoolNext = pool;
    draw_list(&node, origin);
    assert(gPrimPoolNext > pool && gPrimPoolNext < gPrimPoolEnd);

    for (Prim *p = pool; p < gPrimPoolNext; p++) {
        int words = (p->w[1] >> 24) == 0x3E ? 12 : 9;
        /* The original tags the triangle as 9 words although it writes 10. */
        assert((p->w[0] >> 24) == (u32)(words == 12 ? 12 : 9));
        printf("%s %06x", scenario, p->w[0] & 0xFFFFFF);
        for (int i = 1; i <= words; i++) printf(" %08x", p->w[i]);
        putchar('\n');
    }
}

void emit_shaded(void)
{
    /* Camera-relative placements in world units. The reach test of gDrawAttachedModelList
     * admits the retail radius (-3072, which tightens it) only up to 0x13FF0, where the near
     * half of the bowl fails the clip test; radius 0x300 at the same spot fits the screen. */
    const s32 retail = (s16)source16(0x4C);
    emit("shaded-retail", 0x100, 2, retail, 0, 0, 0x13FF0, 0);
    emit("shaded-small", 0x100, 2, 0x300, 0, 0, 0x13FF0, 0);
    /* flags98 bit 0x80 halves the stored width (gHandleDomeMeshEffect.c:76) and sets mesh
     * flag 1, which starts the colour countdown at cnt * div. */
    emit("shaded-halved", 0x100, 3, 0x300, 0, 0, 0x13FF0, 0);
    /* flags1a bit 0x104 (gHandleDomeMeshEffect.c:77): the node's basis is the rotation. */
    static const s32 pitch[9] = { 0x10000, 0, 0, 0, 0, 0x10000, 0, -0x10000, 0 };
    emit("shaded-rotated", 0x100, 0xA, 0x300, 0, 0, 0x13FF0, pitch);
    /* gAllocDomeEffectBlock.c:130 variant: step 0x200, width halved to 1 and flag 1; its flag 8
     * also takes the node basis, so it carries the same pitch. */
    emit("shaded-coarse", 0x200, 0xD, 0x300, 0, 0, 0x13FF0, pitch);
    /* Radius 0x800 at the same spot: the near faces fail the clip test of gDrawShadedModel. */
    emit("shaded-clipped", 0x100, 2, 0x800, 0, 0, 0x13FF0, 0);
    /* Flags 2 and 4 both clear: all 16 corners (corners[12..15]); both set: 4 corners (n == 4). */
    emit("shaded-full", 0x100, 0, 0x300, 0, 0, 0x13FF0, 0);
    emit("shaded-quarter", 0x100, 6, 0x300, 0, 0, 0x13FF0, 0);
    /* Mesh flag 8 clear (gDrawShadedModel.c:286-300): the node basis is ignored, so the same
     * pitch as shaded-rotated must leave the packets identical to shaded-small. */
    emit("shaded-identity", 0x100, 2, 0x300, 0, 0, 0x13FF0, pitch);
}
