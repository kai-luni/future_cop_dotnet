/* Executes unchanged func_80069D68 (gInterpretEntityScript, 80069D68.c) with shared golden
 * vectors for CONFT.MIS purchase scripts.
 *
 * All PS1 globals in 80069D68.c are referenced via extern __asm__("D_800...") symbols and
 * relocated by -0x70000000 into .retailram via --defsym in run.sh.
 */
#include "game/types.h"

extern u8 gScriptVmDisabled __asm__("D_8009F840");
extern s32 gOperandStack[] __asm__("D_800A3320");
extern s32 *gVmCountdowns __asm__("D_8009F9A4");
extern s32 *gOpcodeTable __asm__("D_8009F9F8");
extern s32 *gGameSession __asm__("D_8009FA94");
extern s32 *gScriptVmVars __asm__("D_8009FAD4");
extern s8 gRandomTable[] __asm__("D_800A8540");

extern s32 gInterpretEntityScript(u8 *script, s32 arg1, s32 arg2, void *entity) __asm__("func_80069D68");

/* Linux MIPS o32 syscalls (same minimal runtime as tests/host/outpost-message5/harness.c). */
static s32 sys_read(s32 fd, void *buf, s32 len)
{
    register s32 a0 __asm__("$4") = fd;
    register s32 a1 __asm__("$5") = (s32)buf;
    register s32 a2 __asm__("$6") = len;
    register s32 v0 __asm__("$2") = 4003;
    register s32 a3 __asm__("$7");
    __asm__ volatile("syscall" : "+r"(v0), "=r"(a3) : "r"(a0), "r"(a1), "r"(a2) : "memory");
    return a3 ? -v0 : v0;
}

static s32 sys_write(s32 fd, const void *buf, s32 len)
{
    register s32 a0 __asm__("$4") = fd;
    register s32 a1 __asm__("$5") = (s32)buf;
    register s32 a2 __asm__("$6") = len;
    register s32 v0 __asm__("$2") = 4004;
    register s32 a3 __asm__("$7");
    __asm__ volatile("syscall" : "+r"(v0), "=r"(a3) : "r"(a0), "r"(a1), "r"(a2) : "memory");
    return a3 ? -v0 : v0;
}

static void sys_exit(s32 code)
{
    register s32 a0 __asm__("$4") = code;
    register s32 v0 __asm__("$2") = 4001;
    __asm__ volatile("syscall" : : "r"(v0), "r"(a0));
    for (;;) {}
}

static void put_str(const char *s)
{
    s32 n = 0;
    while (s[n]) n++;
    sys_write(2, s, n);
}

static void put_int(s32 v)
{
    char b[16];
    s32 i = 15;
    u32 u;
    b[i] = 0;
    if (v < 0) { put_str("-"); u = (u32)(-v); } else { u = (u32)v; }
    if (u == 0) { b[--i] = '0'; }
    while (u > 0) { b[--i] = '0' + (u % 10); u /= 10; }
    put_str(&b[i]);
}

/* Recorded engine side effects from 80069D68.c stubs. */
static s32 s_spw_count;
static s32 s_spw_id;
static s32 s_spw_cmd;
static s32 s_spw_arg2;
static s32 s_evt_id;
static s32 s_evt_probe_armed;
static s32 s_evt_trace_kind[8];
static s32 s_evt_trace_arg[8];
static s32 s_evt_trace_count;
static s32 s_random_calls;
static s32 s_random_draws[3];
static s32 s_random_draw_count;
static s32 s_random_draw_index;
static s32 s_group_count, s_group_id, s_group_kind, s_group_value;
static s32 s_tag_count, s_team_count, s_team_id, s_team_kind, s_team_value, s_spw_group_count;

/* Returns the armed signed draws in order, then 0; existing probes arm nothing. */
s32 func_80019668(void)
{
    s_random_calls++;
    if (s_random_draw_index < s_random_draw_count)
        return s_random_draws[s_random_draw_index++];
    return 0;
}
s32 func_80029A60(s32 a, void *e, s32 m) { return 0; }
/* The event probes record both producer calls only while armed, so the corpus reader and the
 * other checks see exactly the old stub behaviour (s_evt_id keeps the last append id). */
void func_800298EC(s32 a) {
    s_evt_id = a;
    if (s_evt_probe_armed && s_evt_trace_count < 8) {
        s_evt_trace_kind[s_evt_trace_count] = 12;
        s_evt_trace_arg[s_evt_trace_count] = a;
        s_evt_trace_count++;
    }
}
void func_80029974(s32 a) {
    if (s_evt_probe_armed && s_evt_trace_count < 8) {
        s_evt_trace_kind[s_evt_trace_count] = 13;
        s_evt_trace_arg[s_evt_trace_count] = a;
        s_evt_trace_count++;
    }
}
s32 func_8004DE80(s32 b, s32 a) { return 0; }
void func_8004DA84(void *e, s32 b, s32 a, s32 m) {}
void func_8004DC64(s32 c, s32 b, s32 a) { s_tag_count++; }
void func_8004DD68(s32 c, s32 b, s32 a) { s_group_count++; s_group_id = c; s_group_kind = b; s_group_value = a; }
void func_8004DDF4(s32 c, s32 b, s32 a) { s_team_count++; s_team_id = c; s_team_kind = b; s_team_value = a; }
void func_8004F0F0(s32 c, s32 b, s32 a) {}
void func_8006158C(s32 c, s32 b, s32 a) { s_spw_count++; s_spw_id = c; s_spw_cmd = b; s_spw_arg2 = a; }
void func_80061600(s32 c, s32 b, s32 a) { s_spw_group_count++; }
void func_800841C4(s32 c, s32 b, s32 a) {}

static s32 s_session[0x50];
static s32 s_ptr_targets[16];
static s32 s_vars[64];
static s32 s_countdowns[32];
static s32 s_optab[32];
static char s_inbuf[65536];
static u8 s_script[256];

/* Controlled D_800A8540 input: production interpreter, same bytecode as managed tests. */
static void check_signed_table(void)
{
    static u8 zero[] = { 0x83, 0x0A, 0x00 };
    static u8 expression[] = { 0x87, 0x83, 0x0A, 0x27, 0x00 };
    static u8 lookup11[] = { 0x83, 0x0B, 0x00 };
    s32 i;

    for (i = 0; i < 128; i++) gRandomTable[i] = 0;
    gScriptVmDisabled = 0;
    gOpcodeTable = s_optab;
    s_optab[3] = 456;
    s_random_calls = 0;
    if (gInterpretEntityScript(zero, 0, -1, 0) != 0) sys_exit(3);
    gRandomTable[3] = -126;
    if (gInterpretEntityScript(zero, 0, -1, 0) != -126) sys_exit(4);
    if (gInterpretEntityScript(expression, 0, -1, 0) != -119) sys_exit(5);
    if (gInterpretEntityScript(lookup11, 0, -1, 0) != 456) sys_exit(6);
    if (s_random_calls != 0) sys_exit(7);
    for (i = 0; i < 128; i++) gRandomTable[i] = 0;
    if (gInterpretEntityScript(zero, 0, -1, 0) != 0) sys_exit(8);
    put_str("rpns opcode10: 0, -126, -119, opcode11 456, random calls 0, reset 0\n");
}

/* Controlled pointer-bank probe: unchanged func_80069D68 arithmetic on the session address words
 * gGameSession[a + 0x39]. Address deltas are compared through session loads (op 16), never through
 * absolute host addresses, and the pointed-to word is observed separately. The same scripts run in
 * tests/FutureCop.Assets.Tests/RpnsSessionAddressWordTests.cs. */
static void check_pointer_arithmetic(void)
{
    static u8 inc1[] = { 0x83, 0x16, 0x00 };
    static u8 dec1[] = { 0x83, 0x1a, 0x00 };
    static u8 add2[] = { 0x82, 0x83, 0x31, 0x00 };
    static u8 sub2[] = { 0x82, 0x83, 0x35, 0x00 };
    static u8 load[] = { 0x04, 0x00, 0x00, 0x00, 0x3c, 0x10, 0x00 };
    static u8 deref[] = { 0x83, 0x11, 0x00 };
    static u8 store30[] = { 0x85, 0x83, 0x1e, 0x00 };
    s32 i, before;

    gScriptVmDisabled = 0;
    gGameSession = s_session;
    for (i = 0; i < 0x50; i++) s_session[i] = 0;
    for (i = 0; i < 16; i++) {
        s_ptr_targets[i] = 0;
        s_session[0x39 + i] = (s32)&s_ptr_targets[i];
    }
    s_ptr_targets[3] = 1234;

    before = gInterpretEntityScript(load, 0, -1, 0);
    if (gInterpretEntityScript(inc1, 0, -1, 0) != 3) sys_exit(20);
    if (gInterpretEntityScript(load, 0, -1, 0) - before != 1) sys_exit(21);
    if (s_ptr_targets[3] != 1234) sys_exit(22);
    if (gInterpretEntityScript(dec1, 0, -1, 0) != 3) sys_exit(23);
    if (gInterpretEntityScript(load, 0, -1, 0) != before) sys_exit(24);
    if (gInterpretEntityScript(deref, 0, -1, 0) != 1234) sys_exit(25);
    if (gInterpretEntityScript(add2, 0, -1, 0) != 3) sys_exit(26);
    if (gInterpretEntityScript(load, 0, -1, 0) - before != 2) sys_exit(27);
    if (s_ptr_targets[3] != 1234) sys_exit(28);
    if (gInterpretEntityScript(sub2, 0, -1, 0) != 3) sys_exit(29);
    if (gInterpretEntityScript(load, 0, -1, 0) != before) sys_exit(30);
    if (gInterpretEntityScript(deref, 0, -1, 0) != 1234) sys_exit(31);
    /* Op 30 is the only slot writer that changes the pointed-to word. */
    if (gInterpretEntityScript(store30, 0, -1, 0) != 1) sys_exit(32);
    if (s_ptr_targets[3] != 5) sys_exit(33);
    if (gInterpretEntityScript(load, 0, -1, 0) != before) sys_exit(34);
    /* 32-bit session word arithmetic wraps like the MIPS addiu/subu. */
    s_session[0x3c] = 0x7fffffff;
    if (gInterpretEntityScript(inc1, 0, -1, 0) != 3) sys_exit(35);
    if (gInterpretEntityScript(load, 0, -1, 0) != (s32)0x80000000) sys_exit(36);
    if (gInterpretEntityScript(dec1, 0, -1, 0) != 3) sys_exit(37);
    if (gInterpretEntityScript(load, 0, -1, 0) != 0x7fffffff) sys_exit(38);
    put_str("rpns bp-arithmetic: index 3, deltas 1/-1/+2/-2, target intact, "
            "op30 target 5, wrap 0x80000000/0x7fffffff\n");
}

/* Controlled entry-order probe: unchanged func_80069D68 returns 1 for a leading zero byte before
 * it checks the gScriptVmDisabled latch (80069D68.c:163-168), and a set latch returns 0 before
 * any dispatch, so the variable store at 80069D68.c:240-242 never runs while disabled. The same
 * scripts run in tests/FutureCop.Assets.Tests/RpnsEntryOrderTests.cs. */
static void check_entry_order(void)
{
    static u8 empty[] = { 0x00 };
    static u8 store[] = { 0x87, 0x83, 0x20, 0x00 };
    s32 i;

    gScriptVmVars = s_vars;
    for (i = 0; i < 64; i++) s_vars[i] = 0;
    s_vars[3] = 42;

    gScriptVmDisabled = 1;
    if (gInterpretEntityScript(empty, 0, -1, 0) != 1) sys_exit(40);
    if (gScriptVmDisabled != 1) sys_exit(41);
    if (gInterpretEntityScript(store, 0, -1, 0) != 0) sys_exit(42);
    if (s_vars[3] != 42) sys_exit(43);
    if (gScriptVmDisabled != 1) sys_exit(44);

    gScriptVmDisabled = 0;
    if (gInterpretEntityScript(store, 0, -1, 0) != 1) sys_exit(45);
    if (s_vars[3] != 7) sys_exit(46);

    /* Restore probe state; the corpus reader also resets the latch and banks per row. */
    gScriptVmDisabled = 0;
    for (i = 0; i < 64; i++) s_vars[i] = 0;
    put_str("rpns entry-order: latch 00 returns 1, latch store returns 0 with variable 3 unchanged, cleared store returns 1 with variable 3 = 7\n");
}

/* The same scripts and sources run in RpnsZeroSourceSeedTests.cs. Op 9 negates the top
 * word; op 39 adds the literal 7 to it. Negative sources leave the initial fallback 1. */
static void check_zero_source_seed(void)
{
    static u8 logical_not[] = { 0x09, 0x00 };
    static u8 add_seven[] = { 0x87, 0x27, 0x00 };
    s32 positive_source = 0x12345678;

    gScriptVmDisabled = 0;
    if (gInterpretEntityScript(logical_not, 0, 0, 0) != 1) sys_exit(50);
    if (gInterpretEntityScript(logical_not, 0, -1, 0) != 0) sys_exit(51);
    if (gInterpretEntityScript(logical_not, 0, -23, 0) != 0) sys_exit(52);
    if (gInterpretEntityScript(logical_not, 0, positive_source, 0) != 0) sys_exit(53);
    if (gInterpretEntityScript(add_seven, 0, 0, 0) != 7) sys_exit(54);
    if (gInterpretEntityScript(add_seven, 0, -1, 0) != 8) sys_exit(55);
    if (gInterpretEntityScript(add_seven, 0, -23, 0) != 8) sys_exit(56);
    if (gInterpretEntityScript(add_seven, 0, positive_source, 0) != 0x1234567f) sys_exit(57);
    put_str("rpns zero-source seed: 09 00 returns 1/0/0, 87 27 00 returns 7/8/source+7\n");
}

/* Controlled saved-argument probe: unchanged func_80069D68 saves arg1 once (80069D68.c:160) and
 * op 5 pushes that same word on every read (80069D68.c:216-218), so 05 83 20 05 00 stores the
 * caller word at gScriptVmVars[3] (op 32, 80069D68.c:240-242) and returns it from the second
 * read. gRetireEntity.c:54 passes a flag-derived bit; -65537 is a synthetic wide word that only
 * detects narrowing, retirement never supplies it. The same script runs in
 * tests/FutureCop.Assets.Tests/RpnsSavedArgumentReplayTests.cs. */
static void check_saved_argument_replay(void)
{
    static u8 replay[] = { 0x05, 0x83, 0x20, 0x05, 0x00 };
    s32 i;

    gScriptVmDisabled = 0;
    gScriptVmVars = s_vars;
    for (i = 0; i < 64; i++) s_vars[i] = 0;
    s_vars[2] = 111;
    s_vars[3] = 222;
    s_vars[4] = 333;

    /* Retirement bit 0 (gRetireEntity.c:54 with the flag clear). */
    if (gInterpretEntityScript(replay, 0, -1, 0) != 0) sys_exit(60);
    if (s_vars[3] != 0) sys_exit(61);
    /* Retirement bit 1 (flag set), same VM state. */
    if (gInterpretEntityScript(replay, 1, -1, 0) != 1) sys_exit(62);
    if (s_vars[3] != 1) sys_exit(63);
    /* Synthetic wide word on the same state: detects narrowing of the saved argument. */
    if (gInterpretEntityScript(replay, -65537, -1, 0) != -65537) sys_exit(64);
    if (s_vars[3] != -65537) sys_exit(65);
    /* Adjacent slots keep their distinct initial contents. */
    if (s_vars[2] != 111) sys_exit(66);
    if (s_vars[4] != 333) sys_exit(67);
    /* Same VM state, different caller word: the second read tracks the new arg1. */
    if (gInterpretEntityScript(replay, 7, -1, 0) != 7) sys_exit(68);
    if (s_vars[3] != 7) sys_exit(69);
    if (s_vars[2] != 111 || s_vars[4] != 333) sys_exit(70);

    /* Restore probe state; the corpus reader also resets the banks per row. */
    for (i = 0; i < 64; i++) s_vars[i] = 0;
    put_str("rpns saved-argument replay: both caller bits land in variable 3 and the result, narrow check intact, adjacent slots untouched\n");
}

/* The same seeded table and scripts run in RpnsOpcodeTableWrapTests.cs. */
static void check_opcode_table_wrap(void)
{
    static u8 index31[] = { 0x9f, 0x0b, 0x00 };
    static u8 index32[] = { 0xa0, 0x0b, 0x00 };
    static u8 index63[] = { 0xbf, 0x0b, 0x00 };
    static u8 index64[] = { 0xc0, 0x0b, 0x00 };
    static u8 negative[] = { 0x01, 0x04, 0x0b, 0x00 };
    s32 i;
    s32 old_optab[32];

    gScriptVmDisabled = 0;
    gOpcodeTable = s_optab;
    for (i = 0; i < 32; i++) {
        old_optab[i] = s_optab[i];
        s_optab[i] = 100 + 7 * i;
    }
    s_random_calls = 0;
    if (gInterpretEntityScript(index31, 0, -1, 0) != 317) sys_exit(71);
    if (gInterpretEntityScript(index32, 0, -1, 0) != 100) sys_exit(72);
    if (gInterpretEntityScript(index63, 0, -1, 0) != 317) sys_exit(73);
    if (gInterpretEntityScript(index64, 0, -1, 0) != 100) sys_exit(74);
    if (s_random_calls != 0) sys_exit(75);
    for (i = 0; i < 32; i++) {
        if (s_optab[i] != 100 + 7 * i) sys_exit(76);
    }
    /* Op 1 complements 4 to -5; op 11 calls the random stub and returns 0 % 5. */
    if (gInterpretEntityScript(negative, 0, -1, 0) != 0) sys_exit(77);
    if (s_random_calls != 1) sys_exit(78);
    for (i = 0; i < 32; i++) {
        if (s_optab[i] != 100 + 7 * i) sys_exit(79);
    }
    /* Keep the prior checks' table contents for the corpus reader. */
    for (i = 0; i < 32; i++) s_optab[i] = old_optab[i];
    s_random_calls = 0;
    put_str("rpns opcode table wrap: indices 31/0/31/0 return the seeded values, zero random calls, table unchanged\n");
}

/* Op 57 consumes three signed words and leaves the prior stack word untouched. The same
 * scripts and callback observations run in RpnsGroupCommandStackTests.cs. */
static void check_group_command_stack(void)
{
    static u8 negative[] = { 0x97, 0xa0, 0xad, 0x01, 0x01, 0x39, 0x00 };
    static u8 positive[] = { 0xc7, 0xa0, 0xad, 0x04, 0x00, 0x00, 0x01, 0x02, 0x39, 0x00 };

    gScriptVmDisabled = 0;
    s_group_count = s_tag_count = s_team_count = s_spw_count = s_spw_group_count = 0;
    if (gInterpretEntityScript(negative, 0, -1, 0) != 23) sys_exit(80);
    if (s_group_count != 1 || s_group_id != 32 || s_group_kind != 45 || s_group_value != -2) sys_exit(81);
    if (s_tag_count || s_team_count || s_spw_count || s_spw_group_count) sys_exit(82);

    s_group_count = s_tag_count = s_team_count = s_spw_count = s_spw_group_count = 0;
    if (gInterpretEntityScript(positive, 0, -1, 0) != 71) sys_exit(83);
    if (s_group_count != 1 || s_group_id != 32 || s_group_kind != 45 || s_group_value != 258) sys_exit(84);
    if (s_tag_count || s_team_count || s_spw_count || s_spw_group_count) sys_exit(85);

    s_group_count = s_tag_count = s_team_count = s_spw_count = s_spw_group_count = 0;
    put_str("rpns group command stack: one callback tuple (32,45,-2) delivered and sentinel 23 returned, no extra stack word\n");
}

/* Same stores and loads as RpnsScriptVariableCapacityTests.cs, using a dedicated 100-word
 * bank bracketed by canaries, rather than the purchase corpus's 64-word bank. */
static void check_script_variable_capacity(void)
{
    static struct { s32 before; s32 vars[100]; s32 after; } guarded;
    static u8 store63[] = { 0x85, 0xbf, 0x20, 0xbf, 0x13, 0x00 };
    static u8 store64[] = { 0x86, 0xc0, 0x20, 0xc0, 0x13, 0x00 };
    static u8 store99[] = { 0x87, 0xe3, 0x20, 0xe3, 0x13, 0x00 };
    static u8 load63[] = { 0xbf, 0x13, 0x00 };
    static u8 load64[] = { 0xc0, 0x13, 0x00 };
    static u8 load99[] = { 0xe3, 0x13, 0x00 };
    s32 i, expected;

    guarded.before = 0x13579bdf;
    guarded.after = 0x2468ace0;
    for (i = 0; i < 100; i++) guarded.vars[i] = 0;
    gScriptVmVars = guarded.vars;
    gScriptVmDisabled = 0;
    if (gInterpretEntityScript(store63, 0, -1, 0) != 5) sys_exit(86);
    if (gInterpretEntityScript(store64, 0, -1, 0) != 6) sys_exit(87);
    if (gInterpretEntityScript(store99, 0, -1, 0) != 7) sys_exit(88);
    if (gInterpretEntityScript(load63, 0, -1, 0) != 5) sys_exit(89);
    if (gInterpretEntityScript(load64, 0, -1, 0) != 6) sys_exit(90);
    if (gInterpretEntityScript(load99, 0, -1, 0) != 7) sys_exit(91);
    for (i = 0; i < 100; i++) {
        expected = i == 63 ? 5 : i == 64 ? 6 : i == 99 ? 7 : 0;
        if (guarded.vars[i] != expected) sys_exit(92);
    }
    if (guarded.before != 0x13579bdf || guarded.after != 0x2468ace0) sys_exit(93);
    gScriptVmVars = s_vars;
    put_str("rpns script variable capacity: slots 63/64/99 return 5/6/7, other words and canaries intact\n");
}

/* Negative op-11 bound: unchanged func_80069D68 takes one func_80019668 draw and folds its
 * sign before the remainder (80069D68.c:302-307), so draws -27, 27 and -43 against the
 * bound -10 return 7, 7 and 3. The same scripts and draws run in
 * tests/FutureCop.Assets.Tests/RpnsNegativeRandomDrawTests.cs. Signed-minimum draws are
 * excluded: the fold overflows there in both engines. */
static void check_negative_random_draw(void)
{
    static u8 bound10[] = { 0x01, 0x09, 0x0B, 0x00 };
    static u8 bound1[] = { 0x01, 0x00, 0x0B, 0x00 };
    s32 i;
    s32 old_optab[32];

    gScriptVmDisabled = 0;
    gOpcodeTable = s_optab;
    for (i = 0; i < 32; i++) {
        old_optab[i] = s_optab[i];
        s_optab[i] = 100 + 7 * i;
    }
    s_random_calls = 0;
    s_random_draws[0] = -27;
    s_random_draws[1] = 27;
    s_random_draws[2] = -43;
    s_random_draw_count = 3;
    s_random_draw_index = 0;

    /* Op 1 complements 9 to -10; op 11 folds the draw sign before % 10. */
    if (gInterpretEntityScript(bound10, 0, -1, 0) != 7) sys_exit(94);
    if (s_random_calls != 1) sys_exit(95);
    if (gInterpretEntityScript(bound10, 0, -1, 0) != 7) sys_exit(96);
    if (s_random_calls != 2) sys_exit(97);
    if (gInterpretEntityScript(bound10, 0, -1, 0) != 3) sys_exit(98);
    if (s_random_calls != 3) sys_exit(99);
    for (i = 0; i < 32; i++) {
        if (s_optab[i] != 100 + 7 * i) sys_exit(100);
    }

    /* Bound -1 still consumes one draw and returns 0. */
    s_random_draws[0] = -27;
    s_random_draw_count = 1;
    s_random_draw_index = 0;
    if (gInterpretEntityScript(bound1, 0, -1, 0) != 0) sys_exit(101);
    if (s_random_calls != 4) sys_exit(102);

    /* Restore probe state; the corpus reader also resets the latch and banks per row. */
    for (i = 0; i < 32; i++) s_optab[i] = old_optab[i];
    s_random_draw_count = 0;
    s_random_draw_index = 0;
    s_random_calls = 0;
    put_str("rpns negative random draw: bound -10 returns 7/7/3 for draws -27/27/-43, cumulative calls 1/2/3, bound -1 returns 0 after one draw, table unchanged\n");
}

/* Op 58 consumes three signed words without pushing, before recipient filtering. The same
 * scripts and observations run in RpnsTeamCommandSignedPayloadTests.cs. */
static void check_team_command_signed_payload(void)
{
    static u8 negative[] = { 0x97, 0x81, 0xcc, 0x01, 0x01, 0x3a, 0x00 };
    static u8 positive[] = { 0xc7, 0x81, 0xcc, 0x04, 0x00, 0x00, 0x01, 0x02, 0x3a, 0x00 };

    gScriptVmDisabled = 0;
    s_group_count = s_tag_count = s_team_count = s_spw_count = s_spw_group_count = 0;
    if (gInterpretEntityScript(negative, 0, -1, 0) != 23) sys_exit(103);
    if (s_team_count != 1 || s_team_id != 1 || s_team_kind != 0x4c || s_team_value != -2) sys_exit(104);
    if (s_group_count || s_tag_count || s_spw_count || s_spw_group_count) sys_exit(105);

    s_group_count = s_tag_count = s_team_count = s_spw_count = s_spw_group_count = 0;
    if (gInterpretEntityScript(positive, 0, -1, 0) != 71) sys_exit(106);
    if (s_team_count != 1 || s_team_id != 1 || s_team_kind != 0x4c || s_team_value != 258) sys_exit(107);
    if (s_group_count || s_tag_count || s_spw_count || s_spw_group_count) sys_exit(108);

    s_group_count = s_tag_count = s_team_count = s_spw_count = s_spw_group_count = 0;
    put_str("rpns team command signed payload: tuples (1,76,-2)/(1,76,258), sentinels 23/71, no group or tag callback\n");
}

/* Ops 12 (gAppendScriptEvent, func_800298EC) and 13 (gQueueScriptEvent, func_80029974) each
 * consume one stack word and push neither result (80069D68.c:314-319), so the word below them
 * survives to the return at 80069D68.c:414-415. The probe records both event calls at the
 * producer boundaries (armed only while it runs) and compares the trace and the return, never
 * stubbed ring internals. The same scripts run in
 * tests/FutureCop.Assets.Tests/RpnsEventStackPreservationTests.cs. */
static void check_event_stack_preservation(void)
{
    static u8 pair[] = { 0x97, 0x91, 0x0c, 0xa2, 0x0d, 0x00 };
    static u8 append_alone[] = { 0xb1, 0x91, 0x0c, 0x00 };
    static u8 queue_alone[] = { 0xb2, 0xa2, 0x0d, 0x00 };

    gScriptVmDisabled = 0;
    s_evt_trace_count = 0;
    s_evt_probe_armed = 1;
    /* Push 23, push 0x11, op 12, push 0x22, op 13: append 0x11 then queue 0x22, return 23. */
    if (gInterpretEntityScript(pair, 0, -1, 0) != 23) sys_exit(109);
    if (s_evt_trace_count != 2) sys_exit(110);
    if (s_evt_trace_kind[0] != 12 || s_evt_trace_arg[0] != 0x11) sys_exit(111);
    if (s_evt_trace_kind[1] != 13 || s_evt_trace_arg[1] != 0x22) sys_exit(112);

    /* Each instruction alone above a distinct sentinel on a fresh stack. */
    s_evt_trace_count = 0;
    if (gInterpretEntityScript(append_alone, 0, -1, 0) != 0x31) sys_exit(113);
    if (s_evt_trace_count != 1 || s_evt_trace_kind[0] != 12 || s_evt_trace_arg[0] != 0x11) sys_exit(114);

    s_evt_trace_count = 0;
    if (gInterpretEntityScript(queue_alone, 0, -1, 0) != 0x32) sys_exit(115);
    if (s_evt_trace_count != 1 || s_evt_trace_kind[0] != 13 || s_evt_trace_arg[0] != 0x22) sys_exit(116);

    s_evt_probe_armed = 0;
    s_evt_trace_count = 0;
    put_str("rpns event stack preservation: 97 91 0C A2 0D 00 appends 0x11 then queues 0x22 once each and returns 23, lone op 12/13 keep sentinels 0x31/0x32\n");
}

/* Separate aligned target words for the same interleaved op-30/op-17 scripts as
 * RpnsAuxiliaryPointerIsolationTests. The address words are compared only to their own
 * real host bindings, never to managed synthetic addresses. */
static void check_auxiliary_pointer_isolation(void)
{
    static s32 auxiliary, effect;
    static u8 store_aux[] = { 0x01, 0x01, 0x81, 0x1e, 0x81, 0x11, 0x00 };
    static u8 store_effect[] = { 0x85, 0x83, 0x1e, 0x83, 0x11, 0x00 };
    static u8 read_aux[] = { 0x81, 0x11, 0x00 };
    static u8 read_effect[] = { 0x83, 0x11, 0x00 };
    s32 order, step, is_effect, expected_aux, expected_effect;

    gScriptVmDisabled = 0;
    gGameSession = s_session;
    for (order = 0; order < 2; order++) {
        auxiliary = 111;
        effect = 222;
        s_session[0x3a] = (s32)&auxiliary;
        s_session[0x3c] = (s32)&effect;
        for (step = 0; step < 2; step++) {
            is_effect = order == (step == 0);
            if (gInterpretEntityScript(is_effect ? store_effect : store_aux, 0, -1, 0)
                != (is_effect ? 5 : -2)) sys_exit(117);
            expected_aux = !is_effect || step == 1 ? -2 : 111;
            expected_effect = is_effect || step == 1 ? 5 : 222;
            if (auxiliary != expected_aux || effect != expected_effect) sys_exit(118);
            if (s_session[0x3a] != (s32)&auxiliary || s_session[0x3c] != (s32)&effect) sys_exit(119);
            if (gInterpretEntityScript(read_aux, 0, -1, 0) != expected_aux) sys_exit(120);
            if (gInterpretEntityScript(read_effect, 0, -1, 0) != expected_effect) sys_exit(121);
            if (s_session[0x3a] != (s32)&auxiliary || s_session[0x3c] != (s32)&effect) sys_exit(122);
        }
    }
    put_str("rpns auxiliary pointer isolation: both store orders return -2/5, targets and bindings independent\n");
}

static s32 hex_val(char c)
{
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return -1;
}

static s32 parse_int(const char **pp)
{
    const char *p = *pp;
    s32 neg = 0, v = 0;
    while (*p == ' ' || *p == '\t') p++;
    if (*p == '-') { neg = 1; p++; }
    while (*p >= '0' && *p <= '9') { v = v * 10 + (*p - '0'); p++; }
    *pp = p;
    return neg ? -v : v;
}

void __main(void) {}

void main(void)
{
    s32 n = 0, r;
    const char *p;
    s32 cases = 0;

    check_signed_table();
    check_pointer_arithmetic();
    check_entry_order();
    check_zero_source_seed();
    check_saved_argument_replay();
    check_opcode_table_wrap();
    check_group_command_stack();
    check_script_variable_capacity();
    check_negative_random_draw();
    check_team_command_signed_payload();
    check_event_stack_preservation();
    check_auxiliary_pointer_isolation();

    while (n < (s32)sizeof(s_inbuf) - 1) {
        r = sys_read(0, s_inbuf + n, (s32)sizeof(s_inbuf) - 1 - n);
        if (r <= 0) break;
        n += r;
    }
    s_inbuf[n] = 0;

    p = s_inbuf;
    while (*p) {
        const char *name;
        s32 name_len = 0;
        s32 slen = 0;
        s32 i, in[9], exp[14], got[14];
        s32 ret;

        while (*p == ' ' || *p == '\t' || *p == '\r' || *p == '\n') p++;
        if (!*p) break;
        if (*p == '#') { while (*p && *p != '\n') p++; continue; }

        name = p;
        while (*p && *p != ' ' && *p != '\t') { p++; name_len++; }
        while (*p == ' ' || *p == '\t') p++;
        while (*p && *p != ' ' && *p != '\t') {
            s32 hi = hex_val(*p++);
            s32 lo = hex_val(*p++);
            s_script[slen++] = (u8)((hi << 4) | lo);
        }
        for (i = 0; i < 9; i++) in[i] = parse_int(&p);
        while (*p == ' ' || *p == '\t') p++;
        if (p[0] == '-' && p[1] == '>') p += 2;
        for (i = 0; i < 14; i++) exp[i] = parse_int(&p);
        while (*p && *p != '\n') p++;

        /* Reset VM state */
        gScriptVmDisabled = 0;
        gGameSession = s_session;
        gScriptVmVars = s_vars;
        gVmCountdowns = s_countdowns;
        gOpcodeTable = s_optab;
        for (i = 0; i < 0x50; i++) s_session[i] = 0;
        for (i = 0; i < 16; i++) {
            s_ptr_targets[i] = 0;
            s_session[0x39 + i] = (s32)&s_ptr_targets[i];
        }
        for (i = 0; i < 64; i++) s_vars[i] = 0;
        for (i = 0; i < 32; i++) s_countdowns[i] = -10;
        s_spw_count = 0; s_spw_id = -1; s_spw_cmd = -1; s_spw_arg2 = -1; s_evt_id = -1;

        s_session[25] = in[0];
        s_session[26] = in[1];
        s_session[27] = in[2];
        s_session[28] = in[3];
        s_session[29] = in[4];
        s_session[30] = in[5];
        if (in[6] >= 0 && in[6] < 64) s_vars[in[6]] = in[7];
        s_session[3] = in[8];

        ret = gInterpretEntityScript(s_script, 0, -1, 0);

        got[0] = ret;
        got[1] = s_session[25];
        got[2] = s_session[26];
        got[3] = s_session[27];
        got[4] = s_session[28];
        got[5] = s_session[29];
        got[6] = s_session[30];
        got[7] = (in[6] >= 0 && in[6] < 64) ? s_vars[in[6]] : 0;
        got[8] = s_ptr_targets[3];
        got[9] = s_spw_count;
        got[10] = s_spw_id;
        got[11] = s_spw_cmd;
        got[12] = s_spw_arg2;
        got[13] = s_evt_id;

        for (i = 0; i < 14; i++) {
            if (got[i] != exp[i]) {
                sys_write(2, name, name_len);
                put_str(": field "); put_int(i);
                put_str(" expected "); put_int(exp[i]);
                put_str(" got "); put_int(got[i]);
                put_str("\n");
                sys_exit(1);
            }
        }
        cases++;
    }
    if (cases < 10) { put_str("too few cases\n"); sys_exit(2); }
    sys_exit(0);
}
