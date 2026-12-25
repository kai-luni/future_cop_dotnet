/* Asset-free geometry. Only the two COP2 helpers are modeled in software:
 * the original pair test, narrow phase, leaves and CPU matrix helpers are linked as-is. */
typedef unsigned int u32;
typedef struct { int x, y, z; } Vec;
typedef struct { int basis[9]; Vec origin; } Pose;
typedef struct { short x, y, z, sx, sy, sz, radius, width; } Box;
typedef struct { int count, stride; Box boxes[6]; } Shape;
typedef struct { char pad[12]; u32 flags; char pad10[0x24]; Shape *shape; } Model;
typedef struct {
    Model *model; Pose pose; Vec center; int radius; short height, width, frame;
} Instance;
typedef struct Entity Entity;
struct Entity {
    int unused; int (*callback)(int, Entity *, Entity *, u32); int id;
    char pad[0x18]; u32 flags; Instance instance;
    char pad74[0x1c]; short distance;
};
char D_800A8DC0[1];  /* Unused: player-candidate recording is disabled. */

extern void pair(Entity *, Entity *, u32) __asm__("func_800620D8");
extern u32 __real_func_80061CAC(Instance *, Instance *);
static int reached, event_count;
static u32 returned_mask, messages[2];
u32 __wrap_func_80061CAC(Instance *a, Instance *b)
{
    reached++;
    returned_mask = __real_func_80061CAC(a, b);
    return returned_mask;
}

static int callback(int message, Entity *self, Entity *other, u32 mask)
{
    if (message == 11 && event_count < 2 && self->id != other->id)
        messages[self->id] = mask;
    event_count++;
    return 0;
}

static short rotation[3][3];
void load_rotation(const int *basis) __asm__("func_80010820");
void load_rotation(const int *basis)
{
    int axis, row;
    for (axis = 0; axis < 3; axis++)
        for (row = 0; row < 3; row++) {
            int component = basis[row * 3 + axis];
            rotation[axis][row] = (axis == 1 ? -component : component) >> 4;
        }
}

void transform_words(const int *source, int *dest, int count) __asm__("func_8001006C");
void transform_words(const int *source, int *dest, int count)
{
    int axis, mac;
    short x, y, z;
    while (count-- > 0) {
        x = source[0] >> 4;
        y = source[1] >> 4;
        z = source[2] >> 4;
        for (axis = 0; axis < 3; axis++) {
            mac = (rotation[axis][0] * x + rotation[axis][1] * y + rotation[axis][2] * z) >> 12;
            dest[axis] = (axis == 1 ? -mac : mac) * 16;
        }
        source += 3;
        dest += 3;
    }
}

static Shape target_boxes = {2, 48, {
    {0,0,0,32,32,32,32,32}, {0,0,0,32,32,32,32,32}, {0},
    {-20,0,0,1,1,1}, {6,0,0,1,1,1}, {0}
}};
static Shape shot_boxes = {3, 32, {
    {0,0,0,32,32,32,32,32}, {0,0,0,32,32,32,32,32},
    {-10,0,0,1,1,1}, {-12,0,0,1,1,1}, {0,0,-20,1,1,1}, {0,0,2,1,1,1}
}};
static Model target_model = {{0}, 0x08000003, {0}, &target_boxes};
static Model shot_model = {{0}, 0x08000002, {0}, &shot_boxes};
static Entity target, shot;

static void write_text(const char *text, int length)
{
    register int number __asm__("$2") = 4004;
    register int fd __asm__("$4") = 1;
    register const char *buffer __asm__("$5") = text;
    register int size __asm__("$6") = length;
    __asm__ volatile("syscall" : "+r"(number) : "r"(fd), "r"(buffer), "r"(size) : "memory", "$7");
}

static void hex(u32 word)
{
    char result[8];
    int i;
    for (i = 0; i < 8; i++)
        result[i] = "0123456789abcdef"[(word >> (28 - 4 * i)) & 15];
    write_text(result, 8);
}

static const struct { int shot_x; u32 target_mask, shot_mask; } cases[] = {
#include "vectors.inc"
};

void __main(void) {}  /* No C runtime initialization needed. */

int main(void)
{
    int i;
    target.callback = shot.callback = callback;
    shot.id = 1;
    target.instance.model = &target_model;
    shot.instance.model = &shot_model;
    target.instance.pose.basis[0] = target.instance.pose.basis[4] = target.instance.pose.basis[8] = 65536;
    shot.instance.pose.basis[2] = -65536;
    shot.instance.pose.basis[4] = shot.instance.pose.basis[6] = 65536;
    target.instance.frame = shot.instance.frame = 1;
    target.instance.radius = shot.instance.radius = 32 * 16;
    target.instance.height = target.instance.width = shot.instance.height = shot.instance.width = 32;
    for (i = 0; i < sizeof(cases) / sizeof(cases[0]); i++) {
        shot.instance.center.x = shot.instance.pose.origin.x = cases[i].shot_x;
        reached = event_count = 0;
        returned_mask = messages[0] = messages[1] = 0;
        pair(&target, &shot, 0x200);
        write_text("x=", 2); hex(cases[i].shot_x);
        write_text(" coarse=", 8); hex(reached);
        write_text(" mask=", 6); hex(returned_mask);
        write_text(" msg11=", 7); hex(event_count);
        write_text(" target=", 8); hex(messages[0]);
        write_text(" shot=", 6); hex(messages[1]); write_text("\n", 1);
        if (reached != 1 || returned_mask != cases[i].target_mask ||
            event_count != (cases[i].target_mask ? 2 : 0) ||
            messages[0] != cases[i].target_mask || messages[1] != cases[i].shot_mask)
            return 1;
    }
    return 0;
}
