/* Golden vector generator for PS1 turret math:
 *   func_8002CC30 (gUpdatePropTick)
 *   func_800600E8 (gAcquireAttackTarget)
 *   func_80060238 (gStepAttackScheduler)
 *   func_800188D0 (gBuildRotationMatrix)
 *   func_8001846C (gSinCos)
 *   func_80095C30 (gAtan2)
 *   func_80010750 (gGteLoadMatrix, COP2 via SIGILL trap)
 *   func_80010234 (gGteTransformVerticesWide, COP2 via SIGILL trap)
 */
#include "game/types.h"

struct Vec { s32 x, y, z; };
struct Frame { s16 vx, vy, vz, pad; u8 pad2[8]; };
struct Frames { u8 pad[8]; struct Frame frame[1]; };
struct Model { u8 pad00[0x10]; s32 anim; u8 pad14[0x20]; struct Frames *frames; };

struct AtkDef {
    u8 pad00[1];
    u8 unk01;
    u8 pad02[4];
    u16 unk06;
    s16 unk08;
    s16 unk0A;
};

struct AtkSlot {
    struct AtkDef *unk00;
    u16 flags04;
    u8 unk06;
    u8 unk07;
    s16 unk08;
    s16 unk0A;
    s32 unk0C;
    s32 unk10;
    s16 unk14;
    s16 unk16;
    struct Obj *unk18;
    s32 unk1C;
    s16 unk20;
    s8 unk22;
    u8 unk23;
    u16 unk24;
    s16 unk26;
};

struct Obj {
    u8 pad00[8];
    s32 id;
    u8 commands[0x1c];
    struct Model *model;
    s32 matrix[12];
    struct Vec pos;
    s32 radius;
    u8 pad6c[4];
    s16 frame;
    u8 pad72[6];
    struct Vec old;
    u8 pad84[0x1c];
    struct AtkSlot slot;
    u8 anim[0xc];
    s16 animFrame;
    u8 padd6[6];
    s16 type;
    u8 mode, flags;
    struct Obj *found;
    s32 foundId;
    s16 speed, range, heading, padEE, timer, yaw, pitch;
    s16 padF6;
};

struct ConftTurretDef {
    s32 id, x, y, z;
    s16 heading, speed, range;
    u8 propFlags, mode, type;
    u16 slotFlags;
    u8 searchMode, targetClass;
    s16 targetVal, slotRange, retryReload;
};

extern struct ConftTurretDef g_conft_defs[3];
extern s16 g_model20_frame0[3];
extern s32 g_atk3_w02;
extern u16 g_atk3_w06;
extern s16 g_atk3_w08;
extern s16 g_atk3_w0a;
extern u8 g_atk3_type;

extern s32 gCommandListHead[] __asm__("D_800A8F90");
extern s32 gUpdatePropTick(struct Obj *self, s32 dt) __asm__("func_8002CC30");
extern void gBuildRotationMatrix(s32 x, s32 y, s32 z, s32 *m) __asm__("func_800188D0");
extern void gGteLoadMatrix(void *m) __asm__("func_80010750");
extern void gGteTransformVerticesWide(void *in, void *out, s32 n) __asm__("func_80010234");

void __main(void) {}

/* ---- Linux MIPS o32 syscalls ---- */
static long sys4(long n, long a, long b, long c, long d)
{
    register long v0 __asm__("$2") = n;
    register long a0 __asm__("$4") = a;
    register long a1 __asm__("$5") = b;
    register long a2 __asm__("$6") = c;
    register long a3 __asm__("$7") = d;
    __asm__ volatile("syscall" : "+r"(v0), "+r"(a3) : "r"(a0), "r"(a1), "r"(a2)
                     : "memory", "$8", "$9", "$10", "$11", "$12", "$13", "$14", "$15", "$24", "$25");
    return v0;
}

static void put_str(const char *s)
{
    int n = 0;
    while (s[n]) n++;
    sys4(4004, 1, (long)s, n, 0);
}

static void put_int(s32 v)
{
    char buf[16];
    int i = 0;
    u32 u;
    if (v < 0) {
        put_str("-");
        u = (u32)(-(v + 1)) + 1u;
    } else {
        u = (u32)v;
    }
    if (u == 0) {
        put_str("0");
        return;
    }
    while (u > 0) {
        buf[i++] = (char)('0' + (u % 10));
        u /= 10;
    }
    while (i > 0) {
        char c = buf[--i];
        sys4(4004, 1, (long)&c, 1, 0);
    }
}

static void put_sp_int(s32 v)
{
    put_str(" ");
    put_int(v);
}

/* ---- COP2 GTE trap handler (matching env_harness.c / gte_ref.c) ---- */
static u32 gd[32], gc[32];

static s32 sx16(u32 v) { return (s32)(s16)v; }

static u32 rd_data(int r)
{
    switch (r) {
    case 1: case 3: case 5: case 8: case 9: case 10: case 11: return (u32)sx16(gd[r]);
    case 7: case 16: case 17: case 18: case 19: return gd[r] & 0xFFFF;
    case 15: return gd[14];
    default: return gd[r];
    }
}
static void wr_data(int r, u32 v)
{
    if (r == 15) { gd[12] = gd[13]; gd[13] = gd[14]; gd[14] = v; return; }
    gd[r] = v;
}
static u32 rd_ctrl(int r)
{
    switch (r) {
    case 4: case 12: case 20: case 26: case 27: case 29: case 30: return (u32)sx16(gc[r]);
    default: return gc[r];
    }
}
static void wr_ctrl(int r, u32 v)
{
    if (r == 31) { v &= 0x7FFFF000u; if (v & 0x7F87E000u) v |= 0x80000000u; }
    gc[r] = v;
}
static s32 mat_el(int base, int i, int j)
{
    int idx = i * 3 + j;
    u32 w = gc[base + idx / 2];
    return (idx & 1) ? (s32)(s16)(w >> 16) : (s32)(s16)w;
}
static s32 sat_ir(long long v, int lm, u32 *fl, u32 bit)
{
    long long lo = lm ? 0 : -0x8000;
    if (v > 0x7FFF) { *fl |= bit; return 0x7FFF; }
    if (v < lo) { *fl |= bit; return (s32)lo; }
    return (s32)v;
}
static void mac_ovf(long long v, int i, u32 *fl)
{
    if (v > 0x7FFFFFFFFFFLL) *fl |= 0x40000000u >> i;
    else if (v < -0x80000000000LL) *fl |= 0x08000000u >> i;
}
static void finish_flag(u32 fl)
{
    if (fl & 0x7F87E000u) fl |= 0x80000000u;
    gc[31] = fl;
}
static int gte_cmd(u32 insn)
{
    int sf = (insn >> 19) & 1, lm = (insn >> 10) & 1, i;
    u32 fl = 0;
    if ((insn & 0x3F) == 0x12) { /* MVMVA */
        int mx = (insn >> 17) & 3, v = (insn >> 15) & 3, cv = (insn >> 13) & 3;
        s32 vec[3], ir[3];
        if (mx == 3 || cv == 2) return -1;
        if (v == 3) { vec[0] = sx16(gd[9]); vec[1] = sx16(gd[10]); vec[2] = sx16(gd[11]); }
        else { vec[0] = sx16(gd[v * 2]); vec[1] = sx16(gd[v * 2] >> 16); vec[2] = sx16(gd[v * 2 + 1]); }
        for (i = 0; i < 3; i++) {
            long long mac = 0;
            if (cv != 3) mac = (long long)(s32)gc[(cv == 0 ? 5 : 13) + i] * 4096;
            mac += (long long)mat_el(mx * 8, i, 0) * vec[0] + (long long)mat_el(mx * 8, i, 1) * vec[1]
                 + (long long)mat_el(mx * 8, i, 2) * vec[2];
            mac_ovf(mac, i, &fl);
            if (sf) mac >>= 12;
            gd[25 + i] = (u32)(s32)mac;
            ir[i] = sat_ir(mac, lm, &fl, 0x01000000u >> i);
            gd[9 + i] = (u32)ir[i];
        }
        finish_flag(fl);
        return 0;
    }
    return -1;
}
static u32 get_reg(unsigned char *uc, int r) { return *(u32 *)(uc + 40 + 8 * r); }
static void set_reg(unsigned char *uc, int r, u32 v)
{
    u32 *p = (u32 *)(uc + 40 + 8 * r);
    if (r == 0) return;
    p[0] = v; p[1] = (v & 0x80000000u) ? 0xFFFFFFFFu : 0;
}
static void on_sigill(int sig, void *info, void *ucv)
{
    unsigned char *uc = ucv;
    u32 *pcp = (u32 *)(uc + 32);
    u32 pc = pcp[0], insn = *(u32 *)pc;
    int rt = (insn >> 16) & 31, rd = (insn >> 11) & 31;
    (void)sig; (void)info;
    if ((insn >> 26) != 0x12) sys4(4001, 3, 0, 0, 0);
    if (insn & 0x02000000u) { if (gte_cmd(insn & 0x01FFFFFFu) < 0) sys4(4001, 4, 0, 0, 0); }
    else switch ((insn >> 21) & 31) {
    case 0: set_reg(uc, rt, rd_data(rd)); break;
    case 2: set_reg(uc, rt, rd_ctrl(rd)); break;
    case 4: wr_data(rd, get_reg(uc, rt)); break;
    case 6: wr_ctrl(rd, get_reg(uc, rt)); break;
    default: sys4(4001, 5, 0, 0, 0);
    }
    pcp[0] = pc + 4; pcp[1] = 0xFFFFFFFFu;
}
struct ksa { u32 flags; void (*handler)(int, void *, void *); u32 mask[4]; };
static int install_sigill(void)
{
    struct ksa sa; int i;
    sa.flags = 8;
    sa.handler = on_sigill;
    for (i = 0; i < 4; i++) sa.mask[i] = 0;
    return (int)sys4(4194, 4, (long)&sa, 0, 16);
}

/* ---- Controlled world dependencies (outside math under test) ---- */
static struct Obj g_cand_obj;
static s32 g_find_valid;
static s32 g_in_range;

void func_8002CB20(void *obj) { (void)obj; }
void func_8005FFB8(void *slot, void *obj) { (void)slot; (void)obj; }
void func_80069D68(void *sub, s32 a, u32 b, void *ctx) { (void)sub; (void)a; (void)b; (void)ctx; }
s32 func_80019668(void) { return 0; }
s32 func_8001A100(s32 *v) { (void)v; return 0; }
void func_80044B34(void *obj, void *anim, s32 dt, s32 z) { (void)obj; (void)anim; (void)dt; (void)z; }
void func_800175F8(void *pm, s32 frame) { (void)pm; (void)frame; }

struct Obj *func_8004E80C(void *ctx, s32 a1, s32 a2, s32 a3, s32 a4, s32 a5, s32 a6)
{
    (void)ctx; (void)a1; (void)a2; (void)a3; (void)a4; (void)a5; (void)a6;
    return g_find_valid ? &g_cand_obj : 0;
}

s32 func_8004E5F0(void *src, void *tgt, s32 maxDist, s32 threshold)
{
    (void)src; (void)tgt; (void)maxDist; (void)threshold;
    return g_in_range ? 0 : -1;
}

s32 func_8005F6E8(void *slot, void *owner, void *second, s32 fireFlag)
{
    (void)owner; (void)second; (void)fireFlag;
    ((u8 *)slot)[0x22] = 0;
    return 1;
}

/* ---- Scenario runner ---- */
static void zero_mem(void *p, int n)
{
    int i;
    u8 *b = (u8 *)p;
    for (i = 0; i < n; i++) b[i] = 0;
}

static struct Obj g_self;
static struct Model g_model;
static struct Frames g_frames;
static struct AtkDef g_atk_def;

static void init_turret(int def_idx, u8 prop_flags_override, s32 tx, s32 ty, s32 tz, s16 init_yaw, s16 init_pitch)
{
    struct ConftTurretDef *d = &g_conft_defs[def_idx];
    zero_mem(&g_self, sizeof(g_self));
    zero_mem(&g_model, sizeof(g_model));
    zero_mem(&g_frames, sizeof(g_frames));
    zero_mem(&g_atk_def, sizeof(g_atk_def));
    zero_mem(&g_cand_obj, sizeof(g_cand_obj));

    g_frames.frame[0].vx = g_model20_frame0[0];
    g_frames.frame[0].vy = g_model20_frame0[1];
    g_frames.frame[0].vz = g_model20_frame0[2];
    g_model.anim = 0;
    g_model.frames = &g_frames;

    g_atk_def.unk01 = g_atk3_type;
    g_atk_def.unk06 = g_atk3_w06;
    g_atk_def.unk08 = g_atk3_w08;
    g_atk_def.unk0A = g_atk3_w0a;

    g_self.id = 100 + d->id;
    g_self.model = &g_model;
    g_self.frame = 0;
    g_self.heading = d->heading;
    g_self.yaw = init_yaw;
    g_self.pitch = init_pitch;
    g_self.speed = d->speed;
    g_self.range = d->range;
    g_self.flags = prop_flags_override ? prop_flags_override : d->propFlags;
    g_self.mode = d->mode;
    g_self.type = d->type;

    g_self.slot.unk00 = &g_atk_def;
    g_self.slot.flags04 = d->slotFlags;
    g_self.slot.unk06 = d->targetClass;
    g_self.slot.unk07 = d->searchMode;
    g_self.slot.unk08 = d->targetVal;
    g_self.slot.unk0A = d->slotRange;
    g_self.slot.unk0C = -0x10000;
    g_self.slot.unk10 = -0x10000;
    g_self.slot.unk14 = d->retryReload;
    g_self.slot.unk16 = 0;
    g_self.slot.unk18 = 0;
    g_self.slot.unk1C = 0;
    g_self.slot.unk20 = (s16)g_atk3_w02;
    g_self.slot.unk22 = 0;
    g_self.slot.unk23 = 0;
    g_self.slot.unk24 = (u16)g_atk3_w0a;
    g_self.slot.unk26 = (s16)g_atk3_w06;

    gBuildRotationMatrix(g_self.yaw, g_self.pitch, 0, g_self.matrix);
    g_self.matrix[9] = tx;
    g_self.matrix[10] = ty;
    g_self.matrix[11] = tz;
    gGteLoadMatrix(g_self.matrix);
    gGteTransformVerticesWide(&g_frames.frame[0], &g_self.pos, 1);
}

static void emit_step(const char *name, int def_idx, int tick, s32 dt, s32 find_valid, s32 in_range, s32 cand_id, s32 cx, s32 cy, s32 cz)
{
    int i;
    s16 init_yaw = g_self.yaw;
    s16 init_pitch = g_self.pitch;
    struct ConftTurretDef *d = &g_conft_defs[def_idx];

    g_find_valid = find_valid;
    g_in_range = in_range;
    g_cand_obj.id = cand_id;
    g_cand_obj.pos.x = cx;
    g_cand_obj.pos.y = cy;
    g_cand_obj.pos.z = cz;

    gUpdatePropTick(&g_self, dt);

    put_str(name);
    put_sp_int(d->id);
    put_sp_int((s32)g_self.flags);
    put_sp_int((s32)g_self.heading);
    put_sp_int((s32)g_self.speed);
    put_sp_int(g_self.matrix[9]);
    put_sp_int(g_self.matrix[10]);
    put_sp_int(g_self.matrix[11]);
    put_sp_int((s32)g_model20_frame0[0]);
    put_sp_int((s32)g_model20_frame0[1]);
    put_sp_int((s32)g_model20_frame0[2]);
    put_sp_int((s32)init_yaw);
    put_sp_int((s32)init_pitch);
    put_sp_int(tick);
    put_sp_int(dt);
    put_sp_int(find_valid);
    put_sp_int(in_range);
    put_sp_int(cand_id);
    put_sp_int(cx);
    put_sp_int(cy);
    put_sp_int(cz);
    put_str(" ->");
    put_sp_int(g_self.slot.unk18 != 0 ? 1 : 0);
    put_sp_int(g_self.slot.unk1C);
    put_sp_int((s32)g_self.slot.unk16);
    put_sp_int((s32)g_self.yaw);
    put_sp_int((s32)g_self.pitch);
    put_sp_int(g_self.pos.x);
    put_sp_int(g_self.pos.y);
    put_sp_int(g_self.pos.z);
    for (i = 0; i < 9; i++) put_sp_int(g_self.matrix[i]);
    put_str("\n");
}

int main(void)
{
    int t;
    if (install_sigill() < 0) return 2;
    gCommandListHead[0] = 0;
    gCommandListHead[1] = 100;

    put_str("# Golden vectors for gUpdatePropTick (8002CC30) and gAcquireAttackTarget (800600E8)\n");
    put_str("# Columns: name recordId propFlags heading speed tx ty tz fx fy fz initYaw initPitch tick dt findValid inRange candId cx cy cz -> targetValid targetId retry16 yaw pitch posX posY posZ w0..w8\n");

    /* 1. Shipped CONFT 18: class-1 acquisition + 12 ticks of steering */
    init_turret(0, 0, g_conft_defs[0].x, -2000, g_conft_defs[0].z, g_conft_defs[0].heading, 0);
    for (t = 1; t <= 12; t++) {
        s32 cx = g_conft_defs[0].x + 20000 + (t % 5) * 3000 + 137 * t;
        s32 cy = 2000 + (t % 5) * 400;
        s32 cz = g_conft_defs[0].z + (t % 5) * 2000 - 91 * t;
        emit_step("conft18_track", 0, t, 8, 1, 1, 1001, cx, cy, cz);
    }

    /* 2. Shipped CONFT 21: no acquisition -> retry countdown -> acquire -> stale drop */
    init_turret(1, 0, g_conft_defs[1].x, -2000, g_conft_defs[1].z, g_conft_defs[1].heading, 0);
    emit_step("conft21_no_acq", 1, 1, 8, 0, 0, 1002, g_conft_defs[1].x + 15000, 2500, g_conft_defs[1].z + 5000);
    emit_step("conft21_retry_wait", 1, 2, 8, 1, 0, 1002, g_conft_defs[1].x + 15000, 2500, g_conft_defs[1].z + 5000);
    g_self.slot.unk16 = 0;
    for (t = 3; t <= 6; t++) {
        emit_step("conft21_acquire", 1, t, 8, 1, 1, 1002, g_conft_defs[1].x + 15000 + t * 500, 2500, g_conft_defs[1].z + 5000 - t * 700);
    }
    /* Advance timeline to fire window so scheduler enters L604B0 and drops stale target */
    g_self.slot.unk24 = (u16)g_atk3_w08;
    g_self.slot.unk26 = 1;
    for (t = 7; t <= 10; t++) {
        emit_step("conft21_stale_drop", 1, t, 8, 0, 0, 1002, g_conft_defs[1].x + 300000, 2500, g_conft_defs[1].z + 250000);
    }

    /* 3. Shipped CONFT 26: class-2 acquisition + 12 ticks of steering */
    init_turret(2, 0, g_conft_defs[2].x, -2000, g_conft_defs[2].z, g_conft_defs[2].heading, 0);
    for (t = 1; t <= 12; t++) {
        s32 cx = g_conft_defs[2].x + 28000 + 500 * t;
        s32 cy = 3000 + 100 * t;
        s32 cz = g_conft_defs[2].z + 19000 - 700 * t;
        emit_step("conft26_track", 2, t, 8, 1, 1, 2001, cx, cy, cz);
    }

    /* 4. Yaw wraparound across 0/4096 boundary */
    init_turret(0, 0, 100000, -2000, 100000, 16, 0);
    emit_step("wrap_neg", 0, 1, 8, 1, 1, 3001, 99000, -2000, 140000);
    init_turret(0, 0, 100000, -2000, 100000, 4080, 0);
    emit_step("wrap_pos", 0, 1, 8, 1, 1, 3002, 106000, -2000, 140000);

    /* 5. Pitch clamp (+-512) and heading +-0x300 clamp (flags 0x59) from spawn pitch=0 */
    init_turret(0, 0, 100000, -2000, 100000, 3072, 0);
    for (t = 1; t <= 7; t++) {
        emit_step("pitch_clamp_neg", 0, t, 8, 1, 1, 4001, 100000, 80000, 105000);
    }
    init_turret(0, 0, 100000, -2000, 100000, 3072, 0);
    for (t = 1; t <= 7; t++) {
        emit_step("pitch_clamp_pos", 0, t, 8, 1, 1, 4002, 100000, -80000, 105000);
    }
    init_turret(0, 0x59, 100000, -2000, 100000, 3072, 0);
    for (t = 1; t <= 10; t++) {
        emit_step("heading_clamp", 0, t, 8, 1, 1, 4003, 140000, -2000, 100000);
    }

    /* 6. Rounding-sensitive state: general x!=0 && y!=0 matrix, GTE >>4/>>12, octagonal planar */
    init_turret(0, 0, 1360731, -2177, 868693, 333, 0);
    emit_step("rounding_oct", 0, 1, 7, 1, 1, 5001, 1381123, 5419, 887011);
    emit_step("rounding_oct", 0, 2, 7, 1, 1, 5001, 1379001, -9113, 899123);
    emit_step("rounding_oct", 0, 3, 7, 1, 1, 5001, 1375417, 7331, 891007);
    init_turret(0, 0, 1360731, -2177, 868693, 333, 0);
    emit_step("rounding_small_planar", 0, 1, 30, 1, 1, 5002, g_self.pos.x + 131, g_self.pos.y + 100, g_self.pos.z + 129);

    return 0;
}
