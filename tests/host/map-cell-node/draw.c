#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "game/types.h"

/* The D_8009F784 node as gUpdateDynamicLightNode.c and gDrawMapCellNode.c read it (0x44 bytes; the
 * only pointer, next, sits at +0x40 under the host ABI too). */
typedef struct { s16 x, y, z, w; } V8;
typedef struct LightNode {
    s16 idx;
    s16 cell;
    s32 key;
    u8 flags;
    u8 rgb[3];
    s32 c;
    s16 d;
    u16 mask;
    s32 margin;
    V8 v[5];
    struct LightNode *next;
} LightNode;

extern void gUpdateDynamicLightNode(LightNode *node, s32 x, s32 z, s32 y, s32 width, s32 depth,
    s32 angle, s32 arg7, s32 arg8) __asm__("func_80049980");
extern void gDrawMapCellNode(LightNode *node, s32 arg1, s32 arg2) __asm__("func_8004A048");
typedef struct { u8 *unk00; } CpyrArg;
extern void gLoadTextureChunksToVram(CpyrArg *arg0) __asm__("func_8005A414");

static LightNode *buckets[13 * 15];
LightNode **gLightGrid __asm__("D_8009F780") = buckets;
s32 gLightGridWidth __asm__("D_8009F78C") = 13;
s32 gLightGridHeight __asm__("D_8009F790") = 15;
static s32 camera[34];
s32 *gCamera __asm__("D_8009F9E4") = camera;
s32 gFrameTime __asm__("D_8009FAA4");
s32 gPlayerCount __asm__("D_8009FA0C") = 1;
typedef struct { u8 b[0x34]; } Pkt;
static Pkt pool[2];
Pkt *gPrimPoolNext __asm__("D_8009F9F0");
Pkt *gPrimPoolEnd __asm__("D_8009FA28");
u8 *gSpriteDescriptorTable __asm__("D_8009F77C");
u8 *gSpriteRegionTable __asm__("D_8009F778");
void **gTextureDescriptorTable __asm__("D_8009F7D8");
s32 gTexDescriptorCount __asm__("D_8009F7DC");

/* ---- GTE models (host stand-ins for the handwritten units, psx-spx semantics as the port's
 * Gte.Mvmva / Gte.Rtps model them: sf=1, lm=0, zero translation as gGteLoadRotation leaves it). */
static s16 R[9];
static s32 H = 0x200, OFX = 160 << 16, OFY = 120 << 16;

static s16 clamp16(s64 v, u32 *flag, u32 bit) {
    if (v > 0x7FFF) { *flag |= bit; return 0x7FFF; }
    if (v < -0x8000) { *flag |= bit; return -0x8000; }
    return (s16)v;
}

static s32 clamp_screen(s64 v, u32 *flag, u32 bit) {
    if (v > 0x3FF) { *flag |= bit; return 0x3FF; }
    if (v < -0x400) { *flag |= bit; return -0x400; }
    return (s32)v;
}

/* func_8001010C: mvmva rotation x V0, stored (IR1, -IR2, IR3); the w word is not written. */
void gte_transform(V8 *in, V8 *out, s32 n) __asm__("func_8001010C");
void gte_transform(V8 *in, V8 *out, s32 n) {
    int i, k;
    for (i = 0; i < n; i++) {
        u32 flag = 0;
        s16 ir[3];
        for (k = 0; k < 3; k++) {
            s64 mac = (s64)R[k * 3] * in[i].x + (s64)R[k * 3 + 1] * in[i].y + (s64)R[k * 3 + 2] * in[i].z;
            ir[k] = clamp16(mac >> 12, &flag, 0x1000000u >> k);
        }
        out[i].x = ir[0];
        out[i].y = (s16)-ir[1];
        out[i].z = ir[2];
    }
}

/* func_8001047C: rtps per vertex, SXY2 + SZ3 into the 8-byte output, one clip byte, OR of FLAG. */
s32 gte_project(V8 *in, V8 *out, u8 *clip, s32 n) __asm__("func_8001047C");
s32 gte_project(V8 *in, V8 *out, u8 *clip, s32 n) {
    s32 width = gPlayerCount == 1 ? 0x140 : 0xA0;
    u32 all = 0;
    int i;
    for (i = 0; i < n; i++) {
        u32 flag = 0;
        s64 mac0 = ((s64)R[0] * in[i].x + (s64)R[1] * in[i].y + (s64)R[2] * in[i].z) >> 12;
        s64 mac1 = ((s64)R[3] * in[i].x + (s64)R[4] * in[i].y + (s64)R[5] * in[i].z) >> 12;
        s64 mac2 = ((s64)R[6] * in[i].x + (s64)R[7] * in[i].y + (s64)R[8] * in[i].z) >> 12;
        s32 ir0 = clamp16(mac0, &flag, 0x1000000);
        s32 ir1 = clamp16(mac1, &flag, 0x800000);
        s32 sz3, q, sx, sy, sxy;
        clamp16(mac2, &flag, 0x400000);
        if (mac2 > 0xFFFF) { flag |= 0x40000; sz3 = 0xFFFF; }
        else if (mac2 < 0) { flag |= 0x40000; sz3 = 0; }
        else sz3 = (s32)mac2;
        if (H >= 2 * sz3) { flag |= 0x20000; q = 0x1FFFF; }
        else {
            s64 qq = ((s64)H * 65536 + sz3 / 2) / sz3;
            q = qq > 0x1FFFF ? 0x1FFFF : (s32)qq;
        }
        sx = clamp_screen((OFX + (s64)ir0 * q) >> 16, &flag, 0x4000);
        sy = clamp_screen((OFY + (s64)ir1 * q) >> 16, &flag, 0x2000);
        sxy = (s32)(((u32)sy << 16) | ((u32)sx & 0xFFFF));
        all |= flag;
        if (flag & (0x1C66u << 12)) {
            clip[i] = 1;
        } else {
            ((s32 *)&out[i])[0] = sxy;
            ((s32 *)&out[i])[1] = sz3;
            clip[i] = (sz3 < 0x400 ? 1 : 0) | (((u32)sxy & 0xFFFF) < (u32)width ? 0x40 : 0)
                | (((u32)sxy >> 16) < 0xF0 ? 0x80 : 0);
        }
    }
    return (s32)all;
}

/* func_80049F4C: C transcription of the inline-asm body of gProjectWorldPointAndExtent.c (FMUL =
 * bits 16..47 of the signed product). */
static s32 fmul(s32 a, s32 b) { return (s32)(((s64)a * b) >> 16); }
s32 project_anchor(s16 *p) __asm__("func_80049F4C");
s32 project_anchor(s16 *p) {
    s32 scale, x, y, offset;
    if (p[2] < 65) return 1;
    scale = (s32)(0x10000000u / (u32)(s32)p[2]);
    x = fmul(p[0] << 13, scale);
    y = fmul(p[1] << 13, scale);
    offset = gPlayerCount == 1 ? 0xA00000 : 0x500000;
    p[0] = (s16)((x + offset) >> 15);
    p[1] = (s16)((0x780000 - y) >> 15);
    p[4] = (s16)(fmul(p[4] << 13, scale) >> 15);
    p[5] = (s16)(fmul(p[5] << 13, scale) >> 15);
    return 0;
}

/* ---- Cpyr loader environment: heap, memcpy, LoadImage into a host VRAM. */
static u16 vram[512][1024];
typedef struct { s16 x, y, w, h; } Rect;
/* The tag-2 arm of gAllocMemory.c:132-146: each block behind its size word, upwards from one free
 * range. The loader asks for the pointer table, then one block per descriptor, then the record table.
 * The first and the last hold pointers, which are wider here, so they live outside the arena; the
 * pointer table keeps its retail footprint in front of the blocks with its pointer words left 0. */
#define ARENA_FRONT 64
static u8 arena[0x800] __attribute__((aligned(8)));
static s32 arenaAt = ARENA_FRONT, allocCall, blockCount;
void *alloc_memory(s32 size, s32 tag) __asm__("func_80017EBC");
void *alloc_memory(s32 size, s32 tag) {
    s32 call = allocCall++, bytes = (size + 7) & ~3;
    u8 *result = arena + arenaAt + 4;
    if (tag != 2) exit(3);
    if (call == 0) blockCount = size / 4;
    if (call <= blockCount) {
        if (arenaAt + bytes > (s32)sizeof(arena)) exit(3);
        memcpy(arena + arenaAt, &bytes, 4);
        arenaAt += bytes;
        if (call > 0) return result;
    }
    return calloc(1, (size_t)size * 2 + 64);
}
void free_block(void *p) __asm__("func_800181D4");
void free_block(void *p) { (void)p; }
void free_descriptors(void) __asm__("func_8005A220");
void free_descriptors(void) { printf("cpyr fail\n"); }
void bios_memcpy(void *d, void *s, s32 n) __asm__("func_8008CD10");
void bios_memcpy(void *d, void *s, s32 n) { memcpy(d, s, (size_t)n); }
void load_image(Rect *r, void *data) __asm__("func_80092F38");
void load_image(Rect *r, void *data) {
    const u8 *src = data;
    int row, col;
    for (row = 0; row < r->h; row++)
        for (col = 0; col < r->w; col++, src += 2)
            vram[r->y + row][r->x + col] = (u16)(src[0] | src[1] << 8);
}
void draw_sync(s32 a) __asm__("func_80092C8C");
void draw_sync(s32 a) { (void)a; }
typedef struct { u8 unk0, unk1, unk2[6]; u8 *unk8; } Item;
typedef struct { s32 count; Item items[1]; } Header;
static Header *hostTable;
void set_sprite_table(void *value) __asm__("func_8004979C");
void set_sprite_table(void *value) { hostTable = value; }

static u32 fnv(int x0, int y0, int w, int h) {
    u32 hash = 2166136261u;
    int x, y;
    for (y = y0; y < y0 + h; y++)
        for (x = x0; x < x0 + w; x++) {
            hash = (hash ^ (vram[y][x] & 0xFF)) * 16777619u;
            hash = (hash ^ (vram[y][x] >> 8)) * 16777619u;
        }
    return hash;
}

/* The retail 12-byte D_8009F77C layout for record r alone: count, shift, frame pointer at +8. The
 * host pointer is 8 bytes and spills into the following 4 bytes, which no record uses because r is
 * the last record the table holds. */
static u8 drawTable[4 + 12 * 16 + 8];
static void use_record(int r) {
    u8 *frames = hostTable->items[r].unk8;
    memset(drawTable, 0, sizeof(drawTable));
    *(s32 *)drawTable = r + 1;
    drawTable[4 + 12 * r] = hostTable->items[r].unk0;
    drawTable[5 + 12 * r] = hostTable->items[r].unk1;
    memcpy(drawTable + 12 + 12 * r, &frames, sizeof(frames));
    gSpriteDescriptorTable = drawTable;
}

static void load_cpyr(const char *path) {
    FILE *f = fopen(path, "rb");
    long size;
    CpyrArg arg;
    int i, j;
    fseek(f, 0, SEEK_END);
    size = ftell(f);
    fseek(f, 0, SEEK_SET);
    arg.unk00 = malloc((size_t)size);
    if (fread(arg.unk00, 1, (size_t)size, f) != (size_t)size) { printf("cpyr short read\n"); exit(1); }
    fclose(f);
    gLoadTextureChunksToVram(&arg);
    printf("cpyr count %d clut %08x pixels %08x\n", hostTable->count,
           fnv(0x140, 0x1E0, 0x40, 0x20), fnv(0x140, 0, 0x40, 0x1E0));
    for (i = 0; i < hostTable->count; i++) {
        printf("cpyr rec %d count %d shift %d frames", i, hostTable->items[i].unk0, hostTable->items[i].unk1);
        for (j = 0; j < hostTable->items[i].unk0 * 8; j++)
            printf(" %02x", hostTable->items[i].unk8[j]);
        printf("\n");
    }
    /* The heap from the pointer table's size word on, and each record's frame pointer in it. */
    printf("cpyr heap bases");
    for (i = 0; i < hostTable->count; i++) printf(" %d", (int)(hostTable->items[i].unk8 - arena) - ARENA_FRONT);
    printf(" bytes");
    for (i = ARENA_FRONT; i < arenaAt; i++) printf(" %02x", arena[i]);
    printf("\n");
}

/* ---- Scenarios. */
static const s16 confRot[9] = { 4096, 0, 0, 0, -3583, -1986, 0, -1986, 3582 };

static void place(LightNode *n, s32 x, s32 z, s32 y, s32 extent, s32 angle, int flags) {
    memset(buckets, 0, sizeof(buckets));
    memset(n, 0, sizeof(*n));
    n->cell = -1;
    n->flags = (u8)flags;
    n->key = -1;
    gUpdateDynamicLightNode(n, x, z, y, extent, extent, angle, 0, 0);
}

static void draw(const char *name, LightNode *n, s32 cx, s32 cy, s32 cz, const s16 *rot,
                 s32 players, s32 ft, s32 a1, s32 a2, int rec) {
    int i;
    memcpy(R, rot, sizeof(R));
    OFX = players == 1 ? 160 << 16 : 0x50 << 16;
    gPlayerCount = players;
    camera[0] = cx; camera[1] = cy; camera[2] = cz;
    gFrameTime = ft;
    use_record(rec);
    memset(pool, 0, sizeof(pool));
    gPrimPoolNext = pool;
    gPrimPoolEnd = pool + 2;
    printf("%s idx %d flags %02x rgb %d %d %d c %d d %d margin %d pts", name, n->idx, n->flags,
           n->rgb[0], n->rgb[1], n->rgb[2], n->c, n->d, n->margin);
    for (i = 0; i < 5; i++) printf(" %d %d %d %d", n->v[i].x, n->v[i].y, n->v[i].z, n->v[i].w);
    printf(" cam %d %d %d rot", cx, cy, cz);
    for (i = 0; i < 9; i++) printf(" %d", rot[i]);
    printf(" h %d ofx %d ofy %d players %d ft %d cell %d %d rec %d out", H, OFX, OFY, players, ft, a1, a2, rec);
    gDrawMapCellNode(n, a1, a2);
    if (gPrimPoolNext == pool) {
        printf(" none\n");
    } else {
        u32 w;
        for (i = 0; i < 13; i++) { memcpy(&w, pool[0].b + i * 4, 4); printf(" %08x", w); }
        printf("\n");
    }
}

static void square(LightNode *n, int flags) {
    /* The CONFT Square muzzle light as gSpawnDynamicLightNode leaves it (square-spawn of
     * map-light-grid.vectors): slot ~5, stamp 5, scale word 0xFFFF (s16 -1), rgb 127/32/32. */
    place(n, 583664, 741382, 13360, 0x500, -4095, flags);
    n->idx = -6;
    n->c = 5;
    n->d = -1;
    n->rgb[0] = 127; n->rgb[1] = 32; n->rgb[2] = 32;
}

/* The same light with the placement size the retail spawn stores (square-spawn-sized of
 * map-light-grid.vectors): gSpawnObjectFromTable.c:380 puts the arm-radius halfword 93 over
 * object->unk12, so the request extent is 186 and the spawn placement scale 2976. */
static void squareSized(LightNode *n, s32 extent, s32 angle, int r, int g, int b) {
    place(n, 583664, 741382, 13360, extent, angle, 0x5A);
    n->idx = -6;
    n->c = 5;
    n->d = -1;
    n->rgb[0] = r; n->rgb[1] = g; n->rgb[2] = b;
}

/* A negative period on a 20-frame record: gDrawMapCellNode.c:192,281 take (quotient % count) with the
 * sign of the quotient, so the frame record is read in front of the block's frames. */
static void negative_frames(void) {
    /* record, frame: 2 and 3 are the two 20-frame descriptors. Record 3 stays inside record 2's block
     * and the size words; record 2 runs through the one-frame blocks into the pointer table. */
    static const int cases[][2] = { {2, -1}, {2, -2}, {2, -3}, {2, -4}, {2, -5}, {2, -6}, {2, -12},
                                    {3, -1}, {3, -2}, {3, -3}, {3, -7}, {3, -19}, {3, -20} };
    char name[64];
    LightNode n;
    unsigned i;
    int kind;
    for (i = 0; i < sizeof(cases) / sizeof(cases[0]); i++)
        for (kind = 0; kind < 3; kind++) {
            /* quad, rotated billboard, axis-aligned billboard */
            place(&n, 583664, 741382, 13360, 0x500, kind == 0 ? -4095 : kind == 1 ? 0x300 : 0,
                  kind == 0 ? 0x5A : kind == 1 ? 0x56 : 0x44);
            n.idx = (s16)-(cases[i][0] + 1);
            n.c = 7;
            n.d = -3;
            n.rgb[0] = 200; n.rgb[1] = 100; n.rgb[2] = 50;
            snprintf(name, sizeof(name), "anim-neg-r%d-f%d-%s", cases[i][0], -cases[i][1],
                     kind == 0 ? "quad" : kind == 1 ? "rot" : "flat");
            draw(name, &n, 581632, 59008, 675571, confRot, 1, 7 + 3 * -cases[i][1] + 2, 5, 4, cases[i][0]);
        }
}

/* gDrawMapCellNode.c:196,283 against a pool of three slots: gPrimPoolEnd is the last slot
 * (gAllocateRenderBuffers.c:100-106), a culled node takes none, and once the cursor stands on the end
 * every packet overwrites that slot. The fourth slot proves nothing is written behind it. */
static void pool_exhaustion(void) {
    static const char *names[5] = { "pool-a", "pool-culled", "pool-b", "pool-c", "pool-d" };
    static Pkt small[4];
    LightNode n[5];
    int i, k;
    u32 w;
    for (i = 0; i < 5; i++) {
        square(&n[i], 0x5A);
        n[i].rgb[0] = (u8)(20 * i + 10);
        if (i == 1) n[i].margin = -0x100000;
        draw(names[i], &n[i], 581632, 59008, 675571, confRot, 1, 10, 5, 4, 5);
    }
    gPrimPoolNext = small;
    gPrimPoolEnd = small + 2;
    for (i = 0; i < 5; i++) gDrawMapCellNode(&n[i], 5, 4);
    printf("pool slots 3 next %d words", (int)(gPrimPoolNext - small));
    for (i = 0; i < 4; i++)
        for (k = 0; k < 13; k++) { memcpy(&w, small[i].b + k * 4, 4); printf(" %08x", w); }
    printf("\n");
}

int main(int argc, char **argv) {
    static const s16 mirror[9] = { -4096, 0, 0, 0, -3583, -1986, 0, -1986, 3582 };
    static const s16 yaw[9] = { 3547, 0, 2048, 993, -3583, -1720, -1791, -1986, 3102 };
    static const int flagsSet[] = { 0x5A, 0x4A, 0x48, 0x6A, 0x5B, 0x7A };
    char name[64];
    LightNode n;
    int i, k;
    if (argc < 2) return 2;
    load_cpyr(argv[1]);

    /* square-draw: the production frame of MapLightGridTests (eye, rotation, cell 5/4, clock 10). */
    square(&n, 0x5A);
    draw("square-draw", &n, 581632, 59008, 675571, confRot, 1, 10, 5, 4, 5);
    /* square-draw-sized: the same production frame with the placement size the retail spawn stores
     * (todo 323 attempt 2). The spawn frame itself runs no gUpdateObjectLights integration
     * (gRunEntityWorldTick.c:103 updates the active bucket before the :109-112 pending drain), so
     * the first rendered frame shows the spawn state: extent 2976, raw angle -4095, unstepped
     * rgb 127/32/32, clock 10. */
    squareSized(&n, 2976, -4095, 127, 32, 32);
    draw("square-draw-sized", &n, 581632, 59008, 675571, confRot, 1, 10, 5, 4, 5);
    /* square-draw-sized-u1: the second rendered frame, after one gUpdateObjectLights.c integration
     * with dt = 5 (:77 size 93 -> 96 -> scale 3072, :78-82 angle -4095 -> -4089, :84-96 colour
     * 127/32/32 -> 118/29/29 with the steps (-423,-106,-106)); clock 15. */
    squareSized(&n, 3072, -4089, 118, 29, 29);
    draw("square-draw-sized-u1", &n, 581632, 59008, 675571, confRot, 1, 15, 5, 4, 5);
    /* Packet layout and draw-mode variants of the same node: POLY_FT4 opaque/semi (flags & 0x30 == 0,
     * bit 1), ABR 2 from bit 5, no-backface bit 0, both high bits. */
    for (i = 0; i < 6; i++) {
        square(&n, flagsSet[i]);
        snprintf(name, sizeof(name), "square-flags-%02x", flagsSet[i]);
        draw(name, &n, 581632, 59008, 675571, confRot, 1, 10, 5, 4, 5);
    }
    /* Mirrored view: the backface test drops it unless flag bit 0 is set. */
    square(&n, 0x5A);
    draw("square-mirror", &n, 581632, 59008, 675571, mirror, 1, 10, 5, 4, 5);
    square(&n, 0x5B);
    draw("square-mirror-nocull", &n, 581632, 59008, 675571, mirror, 1, 10, 5, 4, 5);
    /* Near cull, split-screen width mode and a camera sweep over cull/clip outcomes. */
    square(&n, 0x5A);
    draw("square-near", &n, 583664, 13360, 741382, confRot, 1, 10, 5, 4, 5);
    draw("square-split", &n, 581632, 59008, 675571, confRot, 2, 10, 5, 4, 5);
    for (k = -6; k <= 6; k++) {
        snprintf(name, sizeof(name), "square-sweep-x%d", k);
        draw(name, &n, 581632 + k * 6000, 59008, 675571, confRot, 1, 10, 5, 4, 5);
        snprintf(name, sizeof(name), "square-sweep-z%d", k);
        draw(name, &n, 581632, 59008, 675571 + k * 12000, confRot, 1, 10, 5, 4, 5);
        snprintf(name, sizeof(name), "square-sweep-yaw%d", k);
        draw(name, &n, 581632 + k * 15000, 59008, 675571, yaw, 1, 10, 5, 4, 5);
        snprintf(name, sizeof(name), "square-sweep-y%d", k);
        draw(name, &n, 581632, 13360 + k * 6000, 675571, confRot, 1, 10, 5, 4, 5);
    }
    /* Animated record 2 (20 frames, shift 6): frame ((37 - 0) / 3) % 20 = 12. */
    square(&n, 0x5A);
    n.idx = -3; n.c = 0; n.d = 3;
    draw("anim-quad", &n, 581632, 59008, 675571, confRot, 1, 37, 5, 4, 2);
    /* Billboards (flag bit 2, the flat record of gUpdateDynamicLightNode.c:138-152): rotated (angle
     * stored, bit 3) and axis-aligned, both packet layouts, solo and split. */
    for (k = 0; k < 4; k++) {
        int flags = (k & 1) ? 0x44 : 0x56;
        place(&n, 583664, 741382, 13360, 0x500, (k & 1) ? 0 : 0x300, flags);
        n.idx = -3; n.c = 0; n.d = 3;
        n.rgb[0] = 200; n.rgb[1] = 100; n.rgb[2] = 50;
        snprintf(name, sizeof(name), "billboard-%s-%s", (k & 1) ? "flat" : "rot", (k & 2) ? "split" : "solo");
        draw(name, &n, 581632, 59008, 675571, confRot, (k & 2) ? 2 : 1, 37, 5, 4, 2);
        n.idx = -6; n.c = 5; n.d = -1;
        snprintf(name, sizeof(name), "billboard-%s-%s-r5", (k & 1) ? "flat" : "rot", (k & 2) ? "split" : "solo");
        draw(name, &n, 581632, 59008, 675571, confRot, (k & 2) ? 2 : 1, 10, 5, 4, 5);
    }
    negative_frames();
    pool_exhaustion();
    return 0;
}
