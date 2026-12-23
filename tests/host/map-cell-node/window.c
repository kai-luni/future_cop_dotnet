#include <stdio.h>
#include <string.h>
#include "game/types.h"

/* The D_8009F784 node (0x44 bytes, next at +0x40 under the host ABI too). */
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

typedef struct { s32 mask; u8 pad[12]; } MaskEntry;

extern void gUpdateDynamicLightNode(LightNode *node, s32 x, s32 z, s32 y, s32 width, s32 depth,
    s32 angle, s32 arg7, s32 arg8) __asm__("func_80049980");
extern void gDrawCellWindowObjects(s32 arg0, s32 arg1, MaskEntry *arg2) __asm__("func_8004A924");

/* D_8009F780 13 x 15 as func_80063DC8 sizes it for PA/CONFT.MIS, with zeroed words on both sides: the
 * bucket index of gDrawCellWindowObjects.c:84 and gUpdateDynamicLightNode.c:104 is not checked. The
 * retail neighbours are other heap blocks, which this harness does not model. */
#define OUTSIDE 64
static LightNode *bucketWords[OUTSIDE + 13 * 15 + OUTSIDE];
#define buckets (bucketWords + OUTSIDE)
LightNode **gLightGrid __asm__("D_8009F780") = buckets;
void *gLightNodePool __asm__("D_8009F784");
s32 gLightGridWidth __asm__("D_8009F78C") = 13;
s32 gLightGridHeight __asm__("D_8009F790") = 15;
s32 gLightGridLastCleanupTime __asm__("D_8009F794");
s32 gFrameTime __asm__("D_8009FAA4");

#define NODES 12
static LightNode nodes[NODES];
static const char *current;

static int id_of(const void *p) {
    int i;
    for (i = 0; i < NODES; i++)
        if ((const void *)&nodes[i] == p) return i;
    return -1;
}

/* gDrawMapCellNode is recorded, not run: this binary transfers the window walk, the key/mask gate
 * and the reap trigger; draw.c transfers the node draw itself. */
void record_draw(void *node, s32 arg1, s32 arg2) __asm__("func_8004A048");
void record_draw(void *node, s32 arg1, s32 arg2) {
    printf("%s call %d %d %d\n", current, id_of(node), arg1, arg2);
}

/* func_800195D0: the pool free gReapExpiredLightNodes hands each reaped node to. */
void func_800195D0(void *pool, void *node) {
    (void)pool;
    printf("%s free %d\n", current, id_of(node));
}

typedef struct { s32 x, z, y, extent, angle, flags, key; } Spec;

static void run(const char *name, s32 arg0, s32 arg1, const s32 *masks, s32 ft, s32 last,
                const Spec *spec, int count) {
    MaskEntry entries[25];
    int i;
    current = name;
    memset(bucketWords, 0, sizeof(bucketWords));
    memset(nodes, 0, sizeof(nodes));
    memset(entries, 0, sizeof(entries));
    for (i = 0; i < 25; i++) entries[i].mask = masks[i];
    printf("%s setup origin %d %d ft %d last %d masks", name, arg0, arg1, ft, last);
    for (i = 0; i < 25; i++) printf(" %x", masks[i]);
    printf(" nodes %d", count);
    for (i = 0; i < count; i++) {
        nodes[i].cell = -1;
        nodes[i].flags = (u8)spec[i].flags;
        nodes[i].key = spec[i].key;
        gUpdateDynamicLightNode(&nodes[i], spec[i].x, spec[i].z, spec[i].y, spec[i].extent, spec[i].extent,
                                spec[i].angle, 0, 0);
        printf(" %d %d %d %d %d %x %d", spec[i].x, spec[i].z, spec[i].y, spec[i].extent, spec[i].angle,
               spec[i].flags, spec[i].key);
    }
    printf("\n");
    gFrameTime = ft;
    gLightGridLastCleanupTime = last;
    gDrawCellWindowObjects(arg0, arg1, entries);
    printf("%s last %d\n", name, gLightGridLastCleanupTime);
    for (i = 0; i < count; i++) {
        LightNode *n;
        int cell = nodes[i].cell, found = 0;
        for (n = buckets[cell]; n; n = n->next)
            if (n == &nodes[i]) found = 1;
        printf("%s linked %d %d\n", name, i, found);
    }
}

int main(void) {
    /* Window origin z 3, x 2 covers cells z 3..7, x 2..6. Nodes in cells (z, x) = (5, 4) twice
     * (negative keys tail-append in order), (3, 2), (7, 6), (4, 3) with the subcell masks the
     * placement produces, and one node outside the window (z 9). Keys: -1 always drawn, 100 drawn
     * while ahead of the clock, 40 expired (key <= clock) but kept by flag 0x40, 30 expired and
     * reaped when the trigger fires. */
    static const Spec spec[] = {
        { 583664, 741382, 13360, 0x500, -4095, 0x5A, -1 },   /* cell (5, 4) */
        { 590000, 745000, 13360, 0x500, -4095, 0x5A, -2 },   /* cell (5, 4), behind node 0 */
        { 0x40000 + 0x9000, 0x60000 + 0x9000, 8000, 0x500, 0, 0x5A, 100 }, /* (3, 2) */
        { 0xC0000 + 0x19000, 0xE0000 + 0x19000, 8000, 0x500, 0, 0x5A, 40 }, /* (7, 6) */
        { 0x60000 + 0x5000, 0x80000 + 0x1A000, 8000, 0x500, 0, 0x1A, 30 },  /* (4, 3), no flag 0x40 */
        { 0x60000 + 0x1A000, 0x80000 + 0x5000, 8000, 0x500, 0, 0x5A, -1 },  /* (4, 3) */
        { 0x40000, 0x120000, 8000, 0x500, 0, 0x5A, -1 },     /* (9, 2): outside the window */
    };
    /* Nodes past the grid edges. (z, x) = (11, 15) and (12, 16) are rows 15 and 16 of a 15-row grid;
     * the second is expired and without flag 0x40, but the reap walks only the allocated buckets
     * (gReapExpiredLightNodes.c:49). (0, 14) is a regular cell that the window reaches as column 13 of
     * row 13. (3, -1) lands in front of the grid. (-1, 0) is index -1, which equals the unlinked marker
     * of gUpdateDynamicLightNode.c:105, so that node is never linked. */
    static const Spec outside[] = {
        { 15 * 0x20000 + 0x9000, 11 * 0x20000 + 0x9000, 8000, 0x500, 0, 0x5A, -1 },
        { 16 * 0x20000 + 0x9000, 12 * 0x20000 + 0x9000, 8000, 0x500, 0, 0x1A, 30 },
        { 15 * 0x20000 + 0x12000, 11 * 0x20000 + 0x9000, 8000, 0x500, 0, 0x5A, -1 },
        { 14 * 0x20000 + 0x9000, 0x9000, 8000, 0x500, 0, 0x5A, -1 },
        { -0x20000 + 0x9000, 3 * 0x20000 + 0x9000, 8000, 0x500, 0, 0x5A, -1 },
        { 0x9000, -0x20000 + 0x9000, 8000, 0x500, 0, 0x5A, -1 },
    };
    s32 full[25], partial[25];
    int i;
    for (i = 0; i < 25; i++) {
        full[i] = 0xFFFF;
        partial[i] = (i % 5 == 0) ? 0 : (i % 5 == 2) ? 0xFDFF : (i % 5 == 4) ? 0xFFFF : 0x0200;
    }
    /* No reap: last + 0x4B0 == clock is not below it (gDrawCellWindowObjects.c:71). */
    run("window-full", 3, 2, full, 50, 50 - 0x4B0, spec, 7);
    run("window-partial", 3, 2, partial, 50, 50 - 0x4B0, spec, 7);
    /* Reap: last + 0x4B0 < clock frees the expired node without flag 0x40 before the walk. */
    run("window-reap", 3, 2, full, 50, 50 - 0x4B1, spec, 7);
    /* Clock past the 100 key: node 2 is no longer drawn. */
    run("window-late", 3, 2, full, 100, 100, spec, 7);
    /* Origin shifted so the window holds only part of the nodes. */
    run("window-shift", 4, 3, full, 50, 50, spec, 7);
    /* Window over the high and the low corner of the grid. */
    run("window-past-end", 9, 12, full, 20, 20, outside, 6);
    run("window-past-end-reap", 9, 12, full, 50, 50 - 0x4B1, outside, 6);
    run("window-before-start", -2, -2, full, 20, 20, outside, 6);
    return 0;
}
