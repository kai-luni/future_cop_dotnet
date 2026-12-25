using System.Buffers.Binary;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Extracts the raw <c>RPNS</c> (0x52504E53) bytecode pool from a PS1 mission (<c>.MIS</c>) file
/// (SHOC/SHDR/SDAT framing, matching <c>80024EC8.c</c> and <see cref="MissionEntities"/>).
/// </summary>
public sealed class RpnsPool
{
    private const uint TagShoc = 0x53484F43u;
    private const uint TagShdr = 0x53484452u;
    private const uint TagSdat = 0x53444154u;
    private const uint TagFill = 0x46494C4Cu;
    private const uint TagRpns = 0x52504E53u;
    private const int SectorStride = 0x6000;

    private readonly byte[] _bytes;

    /// <summary>Creates a pool wrapping an already-extracted RPNS bytecode buffer.</summary>
    public RpnsPool(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        _bytes = bytes;
    }

    /// <summary>Raw RPNS pool bytes.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>Total length of the RPNS bytecode pool in bytes.</summary>
    public int Length => _bytes.Length;

    /// <summary>
    /// Returns a slice starting at <paramref name="offset"/> within the RPNS pool, or an empty
    /// span if <paramref name="offset"/> is out of range.
    /// </summary>
    public ReadOnlySpan<byte> Slice(int offset) =>
        (uint)offset < (uint)_bytes.Length ? _bytes.AsSpan(offset) : ReadOnlySpan<byte>.Empty;

    /// <summary>
    /// Extracts the <c>RPNS</c> payload from a mission file's raw bytes. Returns <c>null</c> if
    /// no <c>RPNS</c> SHOC/SHDR/SDAT block is present.
    /// </summary>
    public static RpnsPool? Extract(ReadOnlySpan<byte> missionBytes)
    {
        for (int off = 0; off + 0x20 <= missionBytes.Length; off += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[off..]) != TagShoc)
                continue;
            if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x10)..]) != TagShdr)
                continue;
            if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x18)..]) != TagRpns)
                continue;

            int headerLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 4)..]);
            int pkt = off + headerLen;
            if (pkt + 4 <= missionBytes.Length &&
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[pkt..]) == TagFill)
            {
                pkt = (pkt / SectorStride + 1) * SectorStride;
            }
            if (pkt + 20 > missionBytes.Length)
                return null;
            if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[pkt..]) != TagShoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(pkt + 0x10)..]) != TagSdat)
            {
                return null;
            }

            int pktLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(pkt + 4)..]);
            if (pktLen < 20 || pkt + pktLen > missionBytes.Length)
                return null;

            return new RpnsPool(missionBytes.Slice(pkt + 20, pktLen - 20).ToArray());
        }
        return null;
    }
}

/// <summary>
/// Mutable runtime state backing <see cref="RpnsScriptVm"/> (mirrors the global banks read
/// and written by <c>gInterpretEntityScript</c> in <c>80069D68.c:9-15</c>).
/// </summary>
public sealed class RpnsVmState
{
    /// <summary>gGameSession[3]: active player count (1 = 1P vs Sky Captain, 2 = 2P split-screen).</summary>
    public const int SessionPlayerCount = 3;

    /// <summary>
    /// gGameSession[23] (+0x5C): the game mode word. CONFT.MIS Cact 12's second load script stores 1
    /// in it (op 29), and gUpdatePlayerEntity.c:249 gates the player stat-block writes on
    /// <c>gGameSession-&gt;unk5C == 1</c>.
    /// </summary>
    public const int SessionGameMode = 23;

    /// <summary>
    /// gGameSession[33] (+0x84): Player 1's helipad claim count, the base of the per-player pair
    /// <c>+0x84 + 4 * c1</c> gUpdatePlayerEntity.c:251 tests and the results stat id 12 reads.
    /// </summary>
    public const int SessionHelipadClaimsP1 = 33;

    /// <summary>gGameSession[25] (+0x64): Player 1 / Blue team score points.</summary>
    public const int SessionScoreP1 = 25;

    /// <summary>gGameSession[26] (+0x68): Player 2 / Red team (Sky Captain) score points.</summary>
    public const int SessionScoreP2 = 26;

    /// <summary>gGameSession[27] (+0x6C): Player 1 active tank count (capped at &lt; 20).</summary>
    public const int SessionTanksP1 = 27;

    /// <summary>gGameSession[28] (+0x70): Player 1 active heli count (capped at &lt; 20).</summary>
    public const int SessionHelisP1 = 28;

    /// <summary>gGameSession[29] (+0x74): Player 2 active tank count (capped at &lt; 20).</summary>
    public const int SessionTanksP2 = 29;

    /// <summary>gGameSession[30] (+0x78): Player 2 active heli count (capped at &lt; 20).</summary>
    public const int SessionHelisP2 = 30;

    /// <summary>Session pointer bank slot written with SFX feedback (63 = bought, 73 = denied).</summary>
    public const int PointerBankSfxSlot = 3;

    /// <summary>Feedback value written to pointer-bank slot 3 on a successful purchase.</summary>
    public const int SfxPurchaseAccepted = 63;

    /// <summary>Feedback value written to pointer-bank slot 3 on a rejected purchase.</summary>
    public const int SfxPurchaseDenied = 73;

    /// <summary>
    /// Session index of pointer-bank slot 0. The bank's 32-bit address words are the session words
    /// <c>gGameSession[a + 0x39]</c> (<c>80069D68.c:246-248,258-260,270-272,282-284</c>), so ops
    /// 16/29 (session load/store) read and write them directly. The word a slot points at lives in
    /// <see cref="SessionPointerBank"/>; the address itself stays an opaque 32-bit session word
    /// instead of a native pointer.
    /// </summary>
    public const int PointerBankBase = 0x39;

    /// <summary>gGameSession (D_8009FA94) integer bank.</summary>
    public int[] GameSession { get; }

    /// <summary>
    /// Dereferenced targets of the pointer bank <c>*(s32 *)(gGameSession[a + 0x39])</c>
    /// (<c>80069D68.c:222-224,234-236</c>), indexed by slot. The address words themselves are the
    /// session words at <see cref="PointerBankBase"/> + slot.
    /// </summary>
    public int[] SessionPointerBank { get; }

    /// <summary>gScriptVmVars (D_8009FAD4) integer bank (tank spawn queues and dreadnought latches).</summary>
    public int[] ScriptVars { get; }

    /// <summary>gVmCountdowns (D_8009F9A4) bank; stored pre-multiplied by 5 (<c>80069D68.c:226,238</c>).</summary>
    public int[] Countdowns { get; }

    /// <summary>
    /// gRandomTable (D_800A8540), cleared on mission module initialization (80024A24.c:152-159).
    /// The 128-byte array models the cleared region; outside indices throw instead of reading PS1 RAM.
    /// </summary>
    public sbyte[] MissionTable { get; } = new sbyte[128];

    /// <summary>gOpcodeTable (D_8009F9F8) 32-entry table indexed by op 11 for non-negative operands (<c>80069D68.c:298-300</c>).</summary>
    public int[] OpcodeTable { get; }

    /// <summary>Optional PRNG source for op 11 with negative operands (<c>func_80019668</c>, <c>80069D68.c:302-305</c>).</summary>
    public Func<int>? RandomSource { get; set; }

    /// <summary>gScriptVmDisabled (D_8009F840): when true, scripts return 0 immediately (<c>80069D68.c:166</c>).</summary>
    public bool Disabled { get; set; }

    /// <summary>Invoked by op 59 (<c>func_8004F0F0</c>, <c>80069D68.c:392-394</c>): (loadSlot, mode, entry).</summary>
    public Action<int, int, int>? OnSetPathNodeBlocked { get; set; }

    /// <summary>Invoked by op 60 (<c>func_8006158C</c>, <c>80069D68.c:395-397</c>): (spawnerId, cmd, arg2).</summary>
    public Action<int, int, int>? OnSpawnerCommandById { get; set; }

    /// <summary>Invoked by op 61 (<c>gSendSpawnerCommandByGroup</c>, <c>func_80061600</c>, <c>80069D68.c:398-400</c>): (group, cmd, arg2).</summary>
    public Action<int, int, int>? OnSpawnerCommandByGroup { get; set; }

    /// <summary>
    /// Invoked by op 62 (<c>gSendSceneNodeCommandById</c>, <c>func_800841C4</c>,
    /// <c>80069D68.c:401-403</c>): (nodeId, mode, index). The operand order is the one the retail call
    /// site at <c>8006A4AC-0x8006A4B8</c> sets up - <c>$a0 = c</c> (the id), <c>$a1 = b</c> (the mode)
    /// and <c>$a2 = a</c> (the index) - the same <c>(c, b, a)</c> order the read-only decompilation
    /// prints at <c>gInterpretEntityScript.c:402</c>.
    /// </summary>
    public Action<int, int, int>? OnSceneNodeCommandById { get; set; }

    /// <summary>
    /// Invoked by op 56 when <c>c == 0</c> (<c>gSendEntityCommand(ent, b, a, 1)</c>,
    /// <c>80069D68.c:380-381</c>, <c>8004DA84.c:45-93</c>): (op, arg).
    /// Distinct from <see cref="OnCommandByTag"/> (<c>c != 0</c>, <c>func_8004DC64</c>).
    /// </summary>
    public Action<int, int>? OnSelfEntityCommand { get; set; }

    /// <summary>Invoked by op 56 when <c>c != 0</c> (<c>func_8004DC64</c>, <c>80069D68.c:382-384</c>): (tag, op, arg).</summary>
    public Action<int, int, int>? OnCommandByTag { get; set; }

    /// <summary>
    /// Invoked by op 47 when <c>b == 0</c> (<c>ent-&gt;update(0xC, ent, a, 0)</c>,
    /// <c>80069D68.c:373-374</c>): (script-owning entity, argument). The answer is pushed as the
    /// signed result of the query. <c>entity</c> is null where the caller has no entity to ask.
    /// </summary>
    public Func<LiveEntity?, int, int>? OnSelfMessageQuery { get; set; }

    /// <summary>
    /// Invoked by op 47 when <c>b != 0</c> (<c>gSendMessageByTag(b, a)</c>, <c>func_8004DE80</c>,
    /// <c>80069D68.c:375-377</c>): (tag, argument). The answer of the first matching entity is pushed;
    /// a tag without a match answers 0. Distinct from <see cref="OnCommandByTag"/>, which queues a
    /// command instead of returning a value.
    /// </summary>
    public Func<int, int, int>? OnQueryMessageByTag { get; set; }

    /// <summary>Invoked by op 57 (<c>func_8004DD68</c>, <c>80069D68.c:389-391</c>): (group, op, arg).</summary>
    public Action<int, int, int>? OnCommandByGroup { get; set; }

    /// <summary>
    /// Invoked by op 58 (<c>gSendCommandByTeam</c>, <c>func_8004DDF4</c>, <c>80069D68.c:386-388</c>):
    /// (team, kind, value). The host wires this to <see cref="EntityCommandDispatch.SendCommandByTeam"/>.
    /// </summary>
    public Action<int, int, int>? OnCommandByTeam { get; set; }

    /// <summary>
    /// Script event ring <c>D_800A0BC0</c> written by op 12 (<c>gAppendScriptEvent</c>,
    /// <c>func_800298EC</c>), op 13 (<c>gQueueScriptEvent</c>, <c>func_80029974</c>) and ops 14/15
    /// (<c>gQueueEntityStreamRequest</c>, <c>func_80029A60</c>). The default
    /// instance keeps both retail gates closed (screen state 0, voice volume 0) until a host
    /// injects live probes.
    /// </summary>
    public ScriptEventRing EventRing { get; set; } = new(() => 0u, () => 0);

    /// <summary>
    /// Observer invoked by op 12 after the ring producer (<c>gAppendScriptEvent</c>,
    /// <c>func_800298EC</c>, <c>80069D68.c:317-319</c>): (eventId).
    /// </summary>
    public Action<int>? OnAppendEvent { get; set; }

    /// <summary>
    /// Observer invoked by op 13 after the ring producer (<c>gQueueScriptEvent</c>,
    /// <c>func_80029974</c>, <c>80069D68.c:314-316</c>): (eventId).
    /// </summary>
    public Action<int>? OnQueueEvent { get; set; }

    /// <summary>Invoked by op 30 (<c>80069D68.c:234-236</c>): (slot, value).</summary>
    public Action<int, int>? OnSessionPointerWrite { get; set; }

    public RpnsVmState(int sessionSize = 64, int pointerBankSize = 16, int varsSize = 100, int countdownsSize = 32)
    {
        // The session window also has to hold the pointer bank's address words at +0x39 + slot.
        GameSession = new int[Math.Max(sessionSize, PointerBankBase + pointerBankSize)];
        SessionPointerBank = new int[pointerBankSize];
        ScriptVars = new int[varsSize];
        Countdowns = new int[countdownsSize];
        OpcodeTable = new int[32];
        Array.Fill(Countdowns, -10); // func_80069B58 default
    }

    /// <summary>
    /// Populates <see cref="GameSession"/>[6..9] (<c>+0x18..+0x24</c>) and <see cref="OpcodeTable"/>[0..31]
    /// with <c>(uint)func_80019668() % 1000</c> and binds <see cref="RandomSource"/> to
    /// <paramref name="random"/>, mirroring <c>gInitScriptVmState</c> (<c>80069B58.c:47-54</c>).
    /// </summary>
    public void InitRetailRandomState(RetailRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (GameSession.Length >= 10)
        {
            GameSession[6] = (int)((uint)random.Next() % 1000u); // 80069B58.c:47 (unk18)
            GameSession[7] = (int)((uint)random.Next() % 1000u); // 80069B58.c:48 (unk1C)
            GameSession[8] = (int)((uint)random.Next() % 1000u); // 80069B58.c:49 (unk20)
            GameSession[9] = (int)((uint)random.Next() % 1000u); // 80069B58.c:50 (unk24)
        }
        for (int i = 0; i < OpcodeTable.Length; i++)
            OpcodeTable[i] = (int)((uint)random.Next() % 1000u); // 80069B58.c:52-54
        RandomSource = random.Next;
    }
}

/// <summary>
/// Stack-based RPNS bytecode interpreter mirroring <c>gInterpretEntityScript</c>
/// (<c>func_80069D68</c>, <c>80069D68.c:146-416</c>) for the Precinct Assault purchase, tank-queue,
/// and outpost-capture script paths.
/// </summary>
public static class RpnsScriptVm
{
    private const int StackCapacity = 64;

    /// <summary>
    /// Executes a NUL-terminated RPNS bytecode sequence against <paramref name="state"/>.
    /// Mirrors <c>80069D68.c:146-416</c> for all opcodes used by purchase, tank-queue, and
    /// outpost-capture scripts in <c>CONFT.MIS</c>.
    /// </summary>
    /// <param name="script">Bytecode slice starting at the first opcode byte.</param>
    /// <param name="state">Mutable VM variable banks and engine callbacks.</param>
    /// <param name="arg1">Caller operand exposed via opcode 5 (<c>80069D68.c:216-218</c>).</param>
    /// <param name="arg2">Optional initial stack value pushed when &gt;= 0 (<c>80069D68.c:172-175</c>).</param>
    /// <param name="entity">
    /// Script-owning entity <c>ent</c> (<c>80069D68.c:159</c>); ops 14/15 tag their stream request
    /// with it (<c>:308-313</c>) and op 47 asks it the zero-tag message-12 query (<c>:373-374</c>).
    /// Null when the caller has no entity to tag or query.
    /// </param>
    /// <returns>1 for an empty script, 0 when disabled, or the final top-of-stack word.</returns>
    public static int Execute(ReadOnlySpan<byte> script, RpnsVmState state, int arg1 = 0, int arg2 = -1, object? entity = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (script.IsEmpty || script[0] == 0)
            return 1; // 80069D68.c:163-165
        if (state.Disabled)
            return 0; // 80069D68.c:166-168

        Span<int> stack = stackalloc int[StackCapacity];
        int depth = 1;
        stack[0] = depth; // 80069D68.c:170-171
        if (arg2 >= 0)
        {
            stack[1] = arg2;
            depth = 2; // 80069D68.c:172-175
        }

        int pc = 0;
        do
        {
            int op = script[pc++]; // 80069D68.c:179
            if ((op & 0x80) != 0)
            {
                stack[depth++] = op & 0x7F; // 80069D68.c:180-183
                continue;
            }

            int a = 0, b = 0, c = 0;
            if (op >= 9)
            {
                a = stack[--depth]; // 80069D68.c:184-186
                if (op >= 0x1D)
                {
                    b = stack[--depth]; // 80069D68.c:187-189
                    if (op >= 0x38)
                    {
                        c = stack[--depth]; // 80069D68.c:190-194
                    }
                }
            }

            bool push = false;
            switch (op)
            {
                // Immediates (80069D68.c:198-218)
                case 1: a = ~script[pc++]; push = true; break;
                case 2: a = script[pc++] + 0x80; push = true; break;
                case 3: a = (script[pc++] << 8) | script[pc++]; push = true; break;
                case 4:
                    a = (script[pc++] << 24) | (script[pc++] << 16) | (script[pc++] << 8) | script[pc++];
                    push = true;
                    break;
                case 5: a = arg1; push = true; break;

                // Control flow (80069D68.c:320-327, 367-371)
                case 8: pc += script[pc]; break;
                case 20:
                    if (a == 0) pc += script[pc];
                    else pc++;
                    break;
                case 46:
                    if (b == 0) return a;
                    break;

                // Unary logic (80069D68.c:291-293)
                case 9: a = a == 0 ? 1 : 0; push = true; break;

                // Mission byte table and PRNG / gOpcodeTable (80069D68.c:294-307)
                case 10: a = state.MissionTable[a]; push = true; break;
                case 11:
                    if (a >= 0)
                    {
                        a = state.OpcodeTable[a % state.OpcodeTable.Length];
                    }
                    else
                    {
                        int r = state.RandomSource?.Invoke() ?? 0;
                        int sign = r >> 31;
                        int mag = (sign + r) ^ sign;
                        a = mag % (-a);
                    }
                    push = true;
                    break;

                // Engine events (80069D68.c:314-319)
                case 12:
                    state.EventRing.Append(a); // gAppendScriptEvent (func_800298EC) -> D_800A0BC0
                    state.OnAppendEvent?.Invoke(a);
                    break;
                case 13:
                    state.EventRing.Queue(a); // gQueueScriptEvent (func_80029974) -> D_800A0BC0
                    state.OnQueueEvent?.Invoke(a);
                    break;

                // Entity stream requests (80069D68.c:308-313): both push the retail 0/1 result.
                case 15:
                    a = state.EventRing.QueueEntityStreamRequest(a, entity, priority: true); // func_80029A60
                    push = true;
                    break;
                case 14:
                    a = state.EventRing.QueueEntityStreamRequest(a, entity, priority: false); // func_80029A60
                    push = true;
                    break;

                // Variable loads (80069D68.c:219-230)
                case 16: a = state.GameSession[a]; push = true; break;
                case 17: a = state.SessionPointerBank[a]; push = true; break;
                case 18: a = state.Countdowns[a] / 5; push = true; break;
                case 19: a = state.ScriptVars[a]; push = true; break;

                // Variable stores (80069D68.c:231-242)
                case 29: state.GameSession[a] = b; break;
                case 30:
                    state.SessionPointerBank[a] = b;
                    state.OnSessionPointerWrite?.Invoke(a, b);
                    break;
                case 31: state.Countdowns[a] = b * 5; break;
                case 32: state.ScriptVars[a] = b; break;

                // Variable inc/dec — note 80069D68.c:243-266 pushes index `a` back on stack
                case 21: state.GameSession[a]++; push = true; break;
                // 22/26 move the slot's session address word, never the word it points at.
                case 22: state.GameSession[RpnsVmState.PointerBankBase + a]++; push = true; break;
                case 23: state.Countdowns[a] = unchecked(state.Countdowns[a] + 5); push = true; break;
                case 24: state.ScriptVars[a]++; push = true; break;
                case 25: state.GameSession[a]--; push = true; break;
                case 26: state.GameSession[RpnsVmState.PointerBankBase + a]--; push = true; break;
                case 27: state.Countdowns[a] = unchecked(state.Countdowns[a] - 5); push = true; break;
                case 28: state.ScriptVars[a]--; push = true; break;

                // Variable add/sub assign — note 80069D68.c:267-290 pushes index `a` back on stack
                case 48: state.GameSession[a] += b; push = true; break;
                case 49: state.GameSession[RpnsVmState.PointerBankBase + a] =
                    unchecked(state.GameSession[RpnsVmState.PointerBankBase + a] + b); push = true; break;
                case 50: state.Countdowns[a] = unchecked(state.Countdowns[a] + b * 5); push = true; break;
                case 51: state.ScriptVars[a] += b; push = true; break;
                case 52: state.GameSession[a] -= b; push = true; break;
                case 53: state.GameSession[RpnsVmState.PointerBankBase + a] =
                    unchecked(state.GameSession[RpnsVmState.PointerBankBase + a] - b); push = true; break;
                case 54: state.Countdowns[a] = unchecked(state.Countdowns[a] - b * 5); push = true; break;
                case 55: state.ScriptVars[a] -= b; push = true; break;

                // Comparisons, arithmetic, boolean (80069D68.c:328-366)
                // Note stack order: `b` was pushed first, `a` second.
                case 33: a = b == a ? 1 : 0; push = true; break;
                case 34: a = b != a ? 1 : 0; push = true; break;
                case 35: a = a < b ? 1 : 0; push = true; break;   // 80069D68.c:335 (b > a)
                case 36: a = a <= b ? 1 : 0; push = true; break;  // 80069D68.c:338 (b >= a)
                case 37: a = b < a ? 1 : 0; push = true; break;   // 80069D68.c:341 (b < a)
                case 38: a = a >= b ? 1 : 0; push = true; break;  // 80069D68.c:344 (b <= a)
                case 39: a = a + b; push = true; break;
                case 40: a = b - a; push = true; break;
                case 41: a = a * b; push = true; break;
                // 80069D68.c:355-360: MIPS retail executes signed div/rem with a compiler-emitted
                // `break 7` trap on divisor 0. This managed port guards a != 0 and yields 0 instead
                // of throwing DivideByZeroException.
                case 42: a = a != 0 ? b / a : 0; push = true; break;
                case 43: a = a != 0 ? b % a : 0; push = true; break;
                case 44: a = (b != 0 && a != 0) ? 1 : 0; push = true; break;
                case 45: a = (b != 0 || a != 0) ? 1 : 0; push = true; break;

                // Three-operand engine commands (80069D68.c:379-400)
                case 56:
                    if (c == 0)
                        state.OnSelfEntityCommand?.Invoke(b, a); // 80069D68.c:380-381: gSendEntityCommand(ent, b, a, 1)
                    else
                        state.OnCommandByTag?.Invoke(c, b, a);   // 80069D68.c:382-384: gSendCommandByTag(c, b, a)
                    break;
                case 57: state.OnCommandByGroup?.Invoke(c, b, a); break;
                case 58: state.OnCommandByTeam?.Invoke(c, b, a); break; // 80069D68.c:386-388: gSendCommandByTeam(c, b, a)
                case 59: state.OnSetPathNodeBlocked?.Invoke(c, b, a); break; // 80069D68.c:392-394
                case 60: state.OnSpawnerCommandById?.Invoke(c, b, a); break;
                case 61: state.OnSpawnerCommandByGroup?.Invoke(c, b, a); break; // 80069D68.c:398-400: gSendSpawnerCommandByGroup
                case 62: state.OnSceneNodeCommandById?.Invoke(c, b, a); break; // 80069D68.c:401-403: gSendSceneNodeCommandById

                // Entity message query (80069D68.c:372-378): with b == 0 the script-owning entity
                // answers <c>ent-&gt;update(0xC, ent, a, 0)</c>, otherwise the first D_8009FA40 entry
                // whose +0x14 tag matches answers through gSendMessageByTag(b, a) (func_8004DE80).
                // Both push the signed callback result, so a miss pushes 0 rather than a queued command.
                case 47:
                    if (b == 0)
                        a = state.OnSelfMessageQuery?.Invoke(entity as LiveEntity, a) ?? 0;
                    else
                        a = state.OnQueryMessageByTag?.Invoke(b, a) ?? 0;
                    push = true;
                    break;

                // All opcodes of 80069D68.c are now mapped; unknown bytes still fall through.
                default:
                    break;
            }

            if (push)
                stack[depth++] = a; // 80069D68.c:408-411
        }
        while (pc < script.Length && script[pc] != 0);

        // 80069D68.c:414-415 decrements depth and returns gOperandStack[depth] without a bounds
        // check (reading the word before D_800A3320 on underflow). Return 0 if an unmodelled
        // opcode or malformed script ever empties the operand stack.
        return depth > 0 ? stack[depth - 1] : 0;
    }
}
