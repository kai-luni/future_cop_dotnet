#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include "game/types.h"

struct DrawObj { u8 pad[0x24]; u32 flags; u8 pad2[0x28]; s32 x,y,z; };
struct Slot { s16 a,b; };
struct Extra { u8 pad[0xa4]; u32 mask; u8 colors[8]; struct Slot slots[8]; };
struct Control {
    u8 pad[0x6c]; void *target;
    u8 pad2[0xc1-0x6c-sizeof(void*)]; s8 side;
    u8 pad3[0x300-0xc2]; struct Extra *extra;
    u8 pad4[0x310-0x300-sizeof(void*)]; s8 map;
} __attribute__((packed));
/* The original translations use natural host pointer alignment at +0xAC. */
struct Game { u8 pad[0x24]; u32 flags; u8 pad2[0xAC-0x28]; struct Control *player; u8 pad3[0x2c]; void *model; };
struct Node { u8 pad[8]; s32 id; u8 pad2[0x17]; u8 type; u32 flags; u8 pad3[0x28]; s32 pos[3]; };

s32 gRadarOriginX, gRadarOriginZ, gRadarYawSin, gRadarHeadingCosine, gMapGridHeader = 1;
s32 gMapGridBounds[] = { -32768,0,-65536,0,0x400000,0x400000 };
/* Static palette entries initialized by retail gInitMarkerColorsAndPools (8004CAE4). */
u32 gMarkerColorTable[32] = { [1]=0x0000f8, [2]=0xf80000, [3]=0x00f800, [9]=0x000078 };
u16 gEffectUvV = 0x1234;
u32 gHudTpageClutTable[] = {0x5678099e};
u32 gFrameTime;
s32 gCommandListHead[1];
struct Node *gEffectListHead[8];
struct DrawObj *gPlayerEntities[2], *gSinglePlayerEntity;
u8 session[0x60];
void *gGameSession = session;
u8 packets[32][28] __attribute__((aligned(4)));
u8 *gPacketCursor, *gPacketLimit = &packets[31][0];
u8 camera[0x90], *gCamera = camera;
static const char *scenario;

void gDrawRadarBackgroundAndMarkers(void *, int *, int *);
void gDrawTargetMarkers(void *);
void gDrawTargetMarker(void *);
void gDrawRadarMarkers(void *game) { (void)game; } /* Existing heading/triangle vectors cover this leaf. */
void gEmitSolidTileRect(u8 r, u8 g, u8 b, s16 *rect, u8 blend)
{
    u32 *p = (u32 *)gPacketCursor;
    gPacketCursor += 28;
    p[0] = 0x03000000;
    p[1] = ((0x60u | (blend ? 2 : 0)) << 24) | r | ((u32)g << 8) | ((u32)b << 16);
    p[2] = (u16)rect[0] | ((u32)(u16)rect[1] << 16);
    p[3] = (u16)rect[2] | ((u32)(u16)rect[3] << 16);
}
void gTransformPartVertex(void *model, int part, int *position)
{ (void)model; (void)part; position[0]=160; position[1]=320; position[2]=512; }
int gTraceMapRay(void *origin, void *target, void *hit, int a, int b)
{ (void)origin; (void)target; (void)hit; (void)a; (void)b; return 0; }
void gGteLoadRotation(void *matrix) { (void)matrix; }
void gProjectVertexBatch(void *in, void *out, int *flag, int count)
{ (void)in; (void)out; (void)count; *flag = 0; } /* Identity fixture: tests packet layout, not GTE projection. */

static void reset(const char *name)
{
    scenario = name;
    memset(packets, 0, sizeof packets);
    gPacketCursor = packets[0];
}
static void dump(void)
{
    for (u8 *p = packets[0]; p < gPacketCursor; p += 28) {
        u32 *words = (u32 *)p;
        printf("RADAR %s", scenario);
        for (unsigned i = 0; i <= (words[0] >> 24); ++i) printf(" %08x", words[i]);
        putchar('\n');
    }
}
int main(void)
{
    struct Extra extra = { .mask = 6, .colors = {2}, .slots = {{32,-16}} };
    struct Control ctl = { .extra = &extra };
    struct Game game = { .player = &ctl };
    struct DrawObj player = { .x = 8192, .z = 0 };
    struct Node nodes[] = {
        { .id=1, .type=1, .pos={8192,0,-8192} },
        { .id=2, .type=34, .pos={0,0,0} },
        { .id=3, .type=67, .pos={-8192,0,8192} },
        { .id=4, .type=1, .pos={0,0,0x30000} },
        { .id=5, .type=2, .flags=0x10 },
        { .id=6, .type=23 },
    };
    int origin[] = {0,0,0}, direction[] = {0,0,65536};
    for (unsigned i=0; i < sizeof nodes / sizeof nodes[0]; i++) {
        gEffectListHead[i] = &nodes[i];
        gCommandListHead[0]++;
    }
    gPlayerEntities[0] = &player;

    reset("ring");
    game.flags = 0x10;
    gDrawRadarBackgroundAndMarkers(&game, origin, direction);
    gDrawTargetMarkers(&game);
    dump();

    reset("map");
    ctl.side = ctl.map = 1;
    extra.mask = 2;
    gDrawRadarBackgroundAndMarkers(&game, origin, direction);
    gDrawTargetMarkers(&game);
    dump();

    /* CONFT.MIS tACT headers: player 12 at 0x181fe4, Csac 26 at 0x182770,
     * outposts 41 and 265 at 0x187108 and 0x187f74. The third nearby outpost
     * (61 at 0x18754c) is outside the C blip distance cutoff.
     * This fixture fixes the forward vector to north and uses Cbmp 10's CLUT. */
    reset("conft");
    ctl.side = ctl.map = 0;
    ctl.extra = NULL;
    game.flags = 0;
    origin[0] = 581632;
    origin[2] = 739062;
    gEffectUvV = 0x7f58;
    nodes[0] = (struct Node){ .id=1, .type=3, .flags=0x110148, .pos={697344,0,733190} };
    nodes[1] = (struct Node){ .id=2, .type=3, .flags=0x110148, .pos={623104,0,581632} };
    nodes[2] = (struct Node){ .id=3, .type=3, .flags=0x110148, .pos={684032,0,627206} };
    nodes[3] = (struct Node){ .id=4, .type=1, .flags=0x148, .pos={605952,0,836082} };
    gCommandListHead[0] = 4;
    gDrawRadarBackgroundAndMarkers(&game, origin, direction);
    gDrawTargetMarkers(&game);
    dump();

    /* 0x100 steps in each quadrant: forward = retail gSinCos(heading).
     * The angle codes and sprite positions were independently calculated from
     * gApproximateAngle256, D_8009A234 and gDrawRadarMarker before recording. */
    static const struct { const char *name; int heading, angle, x, y; } oblique[] = {
        {"heading000", 0x000, 0, 50, 43},
        {"heading100", 0x100, 13, 49, 39},
        {"heading500", 0x500, 77, 34, 31},
        {"heading900", 0x900, -115, 27, 46},
        {"headingd00", 0xd00, -51, 42, 54},
    };
    extern void gSinCos(u32, s32 *, s32 *);
    extern int gApproximateAngle256(int, int);
    origin[0] = origin[2] = 0;
    nodes[0] = (struct Node){ .id=1, .type=9, .pos={0x10000,0,0} };
    gCommandListHead[0] = 1;
    for (unsigned i=0; i<sizeof oblique / sizeof oblique[0]; ++i) {
        gSinCos(oblique[i].heading, &direction[0], &direction[2]);
        if (gApproximateAngle256(direction[2], direction[0]) != oblique[i].angle) return 1;
        reset(oblique[i].name);
        gDrawRadarBackgroundAndMarkers(&game, origin, direction);
        gDrawTargetMarkers(&game);
        u32 *blip = (u32 *)packets[4];
        if (gPacketCursor != packets[5] || blip[1] != 0x66000078 ||
            blip[2] != ((u32)oblique[i].y << 16 | (u32)oblique[i].x) ||
            blip[4] != 0x00030003) return 2;
        dump();
    }

    reset("lock");
    u8 target[0x68] __attribute__((aligned(4))) = {0};
    s32 position[] = {1600, 960, 4096};
    memcpy(target + 0x5c, position, sizeof position);
    ctl.target = target;
    game.flags = 0;
    gDrawTargetMarker(&game);
    dump();
    return 0;
}
