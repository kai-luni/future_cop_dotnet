#include <stdio.h>
#include <string.h>
#include "game/types.h"

/* Mirror of the unit's Node (gUpdateDynamicLightNode.c) and TransformPoint, kept field-identical
 * so the driver and the unit agree on every offset under the host ABI (the only pointer, next,
 * sits at +0x40 either way). */
typedef struct TransformPoint { s16 x, y, z, pad; } TransformPoint;
typedef struct Node {
    s16 unk0;
    s16 unk2;
    s32 unk4;
    u8 unk8;
    u8 pad9[9];
    u16 unk12;
    s32 unk14;
    TransformPoint points[5];
    struct Node *next;
} Node;

extern void gUpdateDynamicLightNode(Node *node, s32 x, s32 z, s32 y, s32 width, s32 depth,
    s32 angle, s32 arg7, s32 arg8) __asm__("func_80049980");
extern unsigned short gBuildSubcellMask(int x, int y, int left, int right, int top, int bottom)
    __asm__("func_80083764");

/* D_8009F780 / D_8009F78C / D_8009F790 as func_80063DC8 sizes them for PA/CONFT.MIS: the GRDB
 * header words +0x04 = 14 and +0x08 = 16, each minus one (asm/us/main.s 0x80063FB8-0x80063FC8).
 * D_8009F780 is the pointer variable gAllocLightGrid fills with the allocated bucket array
 * (gAllocLightGrid.c:52-56), so the driver keeps the backing array separate. */
static Node *buckets[13 * 15];
Node **gLightGrid __asm__("D_8009F780") = buckets;
s32 gLightGridWidth __asm__("D_8009F78C") = 13;
s32 gLightGridHeight __asm__("D_8009F790") = 15;

static void reset_grid(void) {
    memset(buckets, 0, sizeof(buckets));
}

/* gSpawnDynamicLightNode.c:169 leaves a fresh pool node at cell -1 with its kind/key words. */
static Node *fresh(Node *n, int flags, int key) {
    memset(n, 0, sizeof(*n));
    n->unk2 = -1;
    n->unk8 = (u8)flags;
    n->unk4 = key;
    return n;
}

static void dump_in(const char *name, s32 x, s32 z, s32 y, s32 w, s32 d,
                    s32 angle, s32 arg7, s32 arg8, int flags, int key) {
    printf("%s in %d %d %d %d %d %d %d %d flags %02x key %d\n",
           name, x, z, y, w, d, angle, arg7, arg8, flags, key);
}

static void dump_node(const char *name, Node *n) {
    int i;
    printf("%s cell %d depth %d mask %04x flags %02x", name, n->unk2, n->unk14, n->unk12, n->unk8);
    for (i = 0; i < 5; i++)
        printf(" p%d %d %d %d", i, n->points[i].x, n->points[i].y, n->points[i].z);
    printf("\n");
}

static void dump_chain(const char *name, int bucket) {
    Node *n;
    printf("%s chain %d", name, bucket);
    for (n = gLightGrid[bucket]; n; n = n->next)
        printf(" %d", n->unk4);
    printf("\n");
}

static int cell_of(s32 x, s32 z) {
    return (z >> 17) + gLightGridWidth * (x >> 17);
}

static void dump_mask(const char *name, int x, int y, int left, int right, int top, int bottom) {
    printf("%s in %d %d %d %d %d %d mask %04x\n", name, x, y, left, right, top, bottom,
           gBuildSubcellMask(x, y, left, right, top, bottom));
}

int main(void) {
    Node a, b, c;

    /* square-spawn: the extent-0x50 request shape at the CONFT Square muzzle position (583664,
     * 13360, 741382) - the shape every shipped kind-0x5D record with a raw size below 0x28 takes
     * (e.g. the MG impact child column 0x54, size 39), with the spawn-call arguments of
     * gSpawnDynamicLightNode.c:182-185: y = surface 0 + (height 835 << 4), extents 0x50 << 4,
     * the raw angle word 0xF001 kept as s16 -4095 (the func_80019668 draw of :170-181 stays
     * excluded), arg7 = unk1E 0, arg8 = unk20 0, kind byte 0x1A | 0x40 = 0x5A, key -1
     * (length = rate 1 * scale -1, gSpawnDynamicLightEffect.c:57). */
    reset_grid();
    dump_in("square-spawn", 583664, 741382, 13360, 0x500, 0x500, -4095, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(fresh(&a, 0x5A, -1), 583664, 741382, 13360, 0x500, 0x500, -4095, 0, 0);
    dump_node("square-spawn", &a);
    dump_chain("square-spawn", cell_of(583664, 741382));

    /* square-spawn-sized: the CONFT Square (slot 0, id 0x00, column 0x14) muzzle light at its
     * observed production spawn position with the placement size the retail spawn stores.
     * gBuildNodePlacement.c:200-202 reads the raw width src+0x36 = 0 for kind 0x5D and :254-255
     * replaces the zero with the anchor's +0x3C halfword - the firing arm instance's frame radius
     * word 93 (gCreateModelNode.c:214-216,:228-236 holder chain, gSetModelFrame.c:74 radius at
     * ModelInstance +0x40, frame record word 6) - which gSpawnObjectFromTable.c:380 stores over
     * object->unk12. gSpawnLightForEffect.c:138-141 then builds the request extent 93 << 1 = 186
     * and gSpawnDynamicLightNode.c:182-185 places the node at 186 << 4 = 2976. */
    reset_grid();
    dump_in("square-spawn-sized", 583664, 741382, 13360, 2976, 2976, -4095, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(fresh(&a, 0x5A, -1), 583664, 741382, 13360, 2976, 2976, -4095, 0, 0);
    dump_node("square-spawn-sized", &a);
    dump_chain("square-spawn-sized", cell_of(583664, 741382));

    /* square-update-1..3: the first three per-frame re-placements of the same node through
     * gUpdateObjectLights.c with dt = 5 (the CONFT solo frame delta). The record (CONFT bank 1
     * column 0x14) carries rate76 = 204, rate7e = 333, rate80 = 0, flags66 = 0x1A and the src+0x3C
     * word 0, so :68/:69-76 leave the velocity and position untouched, :77 steps the size
     * 93 -> 96 -> 99 -> 102 ((204 * 80) >> 12 = 3 per frame), :78-82 step the angle word
     * -4095 -> -4089 -> -4083 -> -4077 ((5 * 333) >> 8 = 6 per frame, the second word stays 0),
     * :97-98 take the scale size << 5 (3072, 3168, 3264) and :119 re-places at the static
     * position (the direct path; the flags1a & 0x100 parent transform is not modelled). */
    dump_in("square-update-1", 583664, 741382, 13360, 3072, 3072, -4089, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(&a, 583664, 741382, 13360, 3072, 3072, -4089, 0, 0);
    dump_node("square-update-1", &a);
    dump_chain("square-update-1", cell_of(583664, 741382));
    dump_in("square-update-2", 583664, 741382, 13360, 3168, 3168, -4083, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(&a, 583664, 741382, 13360, 3168, 3168, -4083, 0, 0);
    dump_node("square-update-2", &a);
    dump_chain("square-update-2", cell_of(583664, 741382));
    dump_in("square-update-3", 583664, 741382, 13360, 3264, 3264, -4077, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(&a, 583664, 741382, 13360, 3264, 3264, -4077, 0, 0);
    dump_node("square-update-3", &a);
    dump_chain("square-update-3", cell_of(583664, 741382));

    /* square-misaligned: the same cell with a height that is not 16-aligned, pinning the
     * y >> 4 translation shift against a direct y. */
    reset_grid();
    dump_in("square-misaligned", 583664, 741382, 13357, 0x500, 0x500, -4095, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(fresh(&a, 0x5A, -1), 583664, 741382, 13357, 0x500, 0x500, -4095, 0, 0);
    dump_node("square-misaligned", &a);
    dump_chain("square-misaligned", cell_of(583664, 741382));

    /* mg-impact: the MG impact child column 0x54 (kind word 0x1E | 0x40 = 0x5E, extent 0x50). */
    reset_grid();
    dump_in("mg-impact", 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0, 0x5E, -1);
    gUpdateDynamicLightNode(fresh(&a, 0x5E, -1), 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0);
    dump_node("mg-impact", &a);
    dump_chain("mg-impact", cell_of(400000, 500000));

    /* mg-child-flat: column 0x4E (kind word 0x2E | 0x40 = 0x6E, flag bit 2 set -> the flat record
     * path of gUpdateDynamicLightNode.c:138-152, extent 0x50 << 1 = 0xA0). */
    reset_grid();
    dump_in("mg-child-flat", 300000, 200000, 6992, 0xA00, 0xA00, -4095, 0, 0, 0x6E, -1);
    gUpdateDynamicLightNode(fresh(&a, 0x6E, -1), 300000, 200000, 6992, 0xA00, 0xA00, -4095, 0, 0);
    dump_node("mg-child-flat", &a);
    dump_chain("mg-child-flat", cell_of(300000, 200000));

    /* relink: node a moves from cell 0 to cell 42 (unlink + relink, :105-133), b tail-appends
     * behind it (negative key, :124-132), c head-inserts ahead (non-negative key, :120-123), and
     * re-placing a inside the same cell leaves the chain untouched. */
    reset_grid();
    dump_in("relink-a0", 100000, 100000, 8992, 0x500, 0x500, -4095, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(fresh(&a, 0x5A, -1), 100000, 100000, 8992, 0x500, 0x500, -4095, 0, 0);
    dump_node("relink-a0", &a);
    dump_chain("relink-a0", 0);
    dump_in("relink-a1", 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(&a, 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0);
    dump_node("relink-a1", &a);
    dump_chain("relink-a1", 0);
    dump_chain("relink-a1", 42);
    dump_in("relink-b", 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0, 0x5A, -2);
    gUpdateDynamicLightNode(fresh(&b, 0x5A, -2), 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0);
    dump_node("relink-b", &b);
    dump_chain("relink-b", 42);
    dump_in("relink-c", 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0, 0x5A, 100);
    gUpdateDynamicLightNode(fresh(&c, 0x5A, 100), 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0);
    dump_node("relink-c", &c);
    dump_chain("relink-c", 42);
    dump_in("relink-a2", 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0, 0x5A, -1);
    gUpdateDynamicLightNode(&a, 400000, 500000, 8992, 0x500, 0x500, -4095, 0, 0);
    dump_node("relink-a2", &a);
    dump_chain("relink-a2", 42);

    /* gBuildSubcellMask edges (gBuildSubcellMask.c:40-69): inside the cell, clamped left/right,
     * fully in another cell (all four sides clamp -> every subcell), an inverted rectangle and
     * negative world coordinates (arithmetic shifts). */
    dump_mask("mask-inside", 0x20000, 0x40000, 0x29000, 0x2F000, 0x49000, 0x4F000);
    dump_mask("mask-clamp-left", 0x20000, 0x40000, 0x1F000, 0x2F000, 0x49000, 0x4F000);
    dump_mask("mask-clamp-right", 0x20000, 0x40000, 0x29000, 0x41000, 0x49000, 0x4F000);
    dump_mask("mask-other-cell", 0x20000, 0x40000, 0x1000, 0xF000, 0x1000, 0xF000);
    dump_mask("mask-inverted", 0x20000, 0x40000, 0x38000, 0x20000, 0x41000, 0x47000);
    dump_mask("mask-negative", -0x20000, -0x40000, -0x1F000, -0x11000, -0x3F000, -0x31000);
    return 0;
}
