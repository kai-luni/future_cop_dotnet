using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>
/// The BIOS card services the retail manager calls, for the card in slot 1. This is the hardware
/// boundary: everything above it is ported. Start calls return false while an operation is pending,
/// like the BIOS returns 0.
/// </summary>
public interface IMemoryCardBios
{
    /// <summary>A0:AB _card_info (func_8008D640).</summary>
    bool CardInfo(int channel);

    /// <summary>A0:AC _card_load (func_8008D650).</summary>
    bool CardLoad(int channel);

    /// <summary>B0:4F _card_read (func_8008D680) of one 0x80-byte sector.</summary>
    bool ReadSector(int channel, int sector, Memory<byte> buffer);

    /// <summary>B0:4E _card_write (func_8008D670) of one 0x80-byte sector. An empty buffer is the null
    /// pointer gApplyBiosStateValue passes when it only clears the new-card flag.</summary>
    bool WriteSector(int channel, int sector, ReadOnlyMemory<byte> buffer);

    /// <summary>B0:50 _new_card (func_8008D6D0): the next operation ignores the new-card flag.</summary>
    void AllowNewCard();

    /// <summary>
    /// Finishes the pending operation, if any, and returns the event specs it raises: the SwCARD event
    /// (class F4000001, only for CardInfo and CardLoad) and the HwCARD event (class F0000011), 0 for
    /// none. Specs: 4 done, 0x8000 error, 0x100 timeout, 0x2000 new or unformatted card.
    /// </summary>
    (int Software, int Hardware) CompleteOperation();
}

/// <summary>
/// The memory-card manager behind D_8009AB08 (func_800206D0, func_8001F180-func_80020024): a state
/// machine driven by eight BIOS card events and a vblank watchdog. Members name the manager offsets
/// they model. The checksummed-sector variant (+0x90C != 0) is left out: every retail writer of that
/// word stores 0.
/// </summary>
public sealed class MemoryCardManager : IProfileCardQueue
{
    public const int SectorBytes = 0x80;
    private static readonly byte[] EmptyLabel = { 0x45, 0x6D, 0x70, 0x74, 0x79, 0 };   // D_8009F260 "Empty"

    private readonly IMemoryCardBios _bios;
    private readonly Action? _savedVSyncCallback; // +0x8CC: savedCallback installed by gAcquireMcCallback (func_80020530)
    private readonly byte[] _sectorBuffer = new byte[SectorBytes];    // +0x914
    private readonly byte[] _systemArea = new byte[0x1200];           // +0x9B0: header, 15 directory frames, 20 replacement frames
    private int _callbackLocks;    // +0x8C4
    private int _eventLocks;       // +0x8C8
    private int _state;            // +0x8F4
    private int _command;          // +0x8F8
    private readonly int _channel; // +0x000, copied to +0x8FC
    private bool _cardLoaded;      // +0x904
    private byte[] _data = Array.Empty<byte>();   // +0x910, buffer
    private int _dataOffset;                      // +0x910, position
    private int _transferEvents;   // +0x994
    private int _sector;           // +0x998
    private int _sectorsLeft;      // +0x99C
    private int _retries;          // +0x9A0
    private int _idleErrors;       // +0x9A8
    private uint _watchdog;        // +0x1BB0
    private int _fileSlot;         // +0x1BB4

    /// <param name="channel">gInitMcState (func_80020618) argument; retail opens channel 0, slot 1.</param>
    /// <param name="savedVSyncCallback">Previous VSync slot-4 callback (<c>D_8009DD30[4]</c>, retail
    /// <c>gFrameCallback</c> <c>func_8001EFF8</c>) captured into +0x8CC by <c>gAcquireMcCallback</c>
    /// (<c>func_80020530</c>) and chained at the end of <c>gMcWatchdogTick</c> (<c>func_80020024</c>).</param>
    public MemoryCardManager(IMemoryCardBios bios, int channel = 0, Action? savedVSyncCallback = null)
    {
        _bios = bios ?? throw new ArgumentNullException(nameof(bios));
        _channel = channel << 4;
        _savedVSyncCallback = savedVSyncCallback;
    }

    /// <summary>func_800207B4 gReadCardOperationResult, +0x900: the channel (0) when a card is ready,
    /// -1 unformatted, -2 checking, -3 no card or failed, -4 reading, -5 writing.</summary>
    public int OperationResult { get; private set; }

    /// <summary>func_8001F37C gGetMcPendingFlag, +0x9A4: set by a refused or failed operation.</summary>
    public int PendingFlag { get; private set; }

    public Memory<byte> DirectoryFrames => _systemArea.AsMemory(SectorBytes, 15 * SectorBytes);   // +0xA30
    public ReadOnlyMemory<byte> EmptySlotLabel => EmptyLabel;

    /// <summary>func_80020A9C gIsCardResultUsable (gIsCardResultUsable.c:33-53): -1, -2 and any
    /// nonnegative result. The second read for -3 returns the same word here.</summary>
    public int IsCardResultUsable(int argument) => OperationResult is -1 or -2 or >= 0 ? 1 : 0;

    /// <summary>func_800206D0 gResetMcManager (gResetMcManager.c:59-84).</summary>
    public void Reset()
    {
        _state = 0;
        _command = 0;
        _data = Array.Empty<byte>();
        _dataOffset = 0;
        OperationResult = -2;
        _cardLoaded = false;
        _transferEvents = 0;
        _sector = 0;
        _retries = 3;
        _idleErrors = 1;
        PendingFlag = 0;
        _watchdog = 0;
        Array.Clear(_sectorBuffer);
        Array.Clear(_systemArea);
        _callbackLocks++;     // func_80020530 gAcquireMcCallback
        _eventLocks++;        // func_80020120 gAcquireMcEvents
        _bios.CardInfo(_channel);
    }

    /// <summary>func_8002078C gReleaseCardEventServices.</summary>
    public void ReleaseServices()
    {
        _eventLocks--;        // func_8002036C gReleaseMcEvents
        _callbackLocks--;     // func_8002059C gReleaseMcCallback
    }

    /// <summary>
    /// One vblank: the BIOS events of an operation that finished, then the watchdog callback. The BIOS
    /// raises the SwCARD event of an operation from inside its HwCARD completion, so it arrives first;
    /// <see cref="OnTransferDone"/> relies on that order. Handlers follow gAcquireMcEvents.c:71-78.
    /// When <paramref name="invokeSavedVSyncCallback"/> is true (default), <c>gMcWatchdogTick</c>
    /// (<c>func_80020024</c>) chains to <c>savedCallback</c> (+0x8CC = <c>gFrameCallback</c>); callers
    /// that already ran <c>gFrameCallback</c> earlier in the same vblank pass <c>false</c>.
    /// </summary>
    public void VBlank(bool invokeSavedVSyncCallback = true)
    {
        var (software, hardware) = _bios.CompleteOperation();
        if (_eventLocks > 0)
        {
            switch (software)
            {
                case 4: OnDispatch(); break;
                case 0x8000: OnServiceError(writeError: true); break;
                case 0x100: OnServiceError(writeError: false); break;
                case 0x2000: OnNewCard(); break;
            }
            switch (hardware)
            {
                case 4: OnTransferDone(); break;
                case 0x8000: OnTransferError(); break;
                case 0x100: OnTransferError(); break;
                case 0x2000: OnTransferAborted(); break;
            }
        }
        if (_callbackLocks > 0) OnWatchdog(invokeSavedVSyncCallback);
    }

    /// <summary>func_8001F180 gIsMcManagerBusy.</summary>
    private bool Busy => _state != 0 || _command != 0;

    /// <summary>func_8001F1B8 gQueueMcOpMode2: read.</summary>
    public void QueueRead(int sector, int sectorCount, byte[] buffer, int offset) =>
        Queue(2, sector, sectorCount, buffer, offset);

    /// <summary>func_8001F24C gQueueMcOpMode3: write into an existing file.</summary>
    public void QueueWrite(int sector, int sectorCount, byte[] buffer, int offset) =>
        Queue(3, sector, sectorCount, buffer, offset);

    /// <summary>func_8001F2E0 gQueueMcOpMode6: write, then store the directory frame of the file's slot.</summary>
    public void QueueCreate(int sector, int sectorCount, byte[] buffer, int offset)
    {
        if (Queue(6, sector, sectorCount, buffer, offset)) _fileSlot = sector >> 6;
    }

    private bool Queue(int command, int sector, int sectorCount, byte[] buffer, int offset)
    {
        if (Busy)
        {
            PendingFlag = 1;
            return false;
        }
        _sector = sector;
        _sectorsLeft = sectorCount;
        _data = buffer;
        _dataOffset = offset;
        _transferEvents = 0;
        PendingFlag = 0;
        _command = command;
        return true;
    }

    /// <summary>func_80020B64 gPrepareCardFormat (gPrepareCardFormat.c:37-102): builds the blank system
    /// area and stages its 0x24 sectors. False when the manager is busy; the area is rebuilt anyway.</summary>
    public bool PrepareFormat()
    {
        Array.Clear(_systemArea);
        for (int i = 0; i < 16; i++)
        {
            Span<byte> frame = _systemArea.AsSpan(i * SectorBytes, SectorBytes);
            if (i == 0)
            {
                frame[0] = 0x4D;
                frame[1] = 0x43;
            }
            else
            {
                frame[0] = 0xA0;
                BinaryPrimitives.WriteUInt16LittleEndian(frame[8..], 0xFFFF);
            }
            frame[0x7F] = FrameChecksum(frame);
        }
        for (int i = 0x10; i < 0x24; i++)      // func_80020B28 gInitCardReplacementFrames
        {
            Span<byte> frame = _systemArea.AsSpan(i * SectorBytes, SectorBytes);
            frame[..4].Fill(0xFF);
            BinaryPrimitives.WriteUInt16LittleEndian(frame[8..], 0xFFFF);
        }
        if (Busy) return false;
        _sector = 1;
        _sectorsLeft = 0x23;
        _data = _systemArea;
        _dataOffset = SectorBytes;
        _transferEvents = 0;
        PendingFlag = 0;
        _fileSlot = 0;
        _command = 5;
        return true;
    }

    /// <summary>XOR of the first 0x7F bytes of a directory frame.</summary>
    internal static byte FrameChecksum(ReadOnlySpan<byte> frame)
    {
        byte checksum = 0;
        for (int i = 0; i < 0x7F; i++) checksum ^= frame[i];
        return checksum;
    }

    private void Idle()
    {
        _state = 0;
        _bios.CardInfo(_channel);
    }

    private void Fail(bool forgetCard = true)
    {
        _command = 0;
        if (forgetCard) _cardLoaded = false;
        Idle();
    }

    // func_8001FAB8 gMcDispatchStep: _card_info or _card_load succeeded.
    private void OnDispatch()
    {
        _watchdog = 0;
        _idleErrors = 1;
        if (_state == 1)
        {
            _cardLoaded = true;
            if (_command != 0)
            {
                OperationResult = -3;
                Fail();
                return;
            }
            _sector = 0;                       // read header and directory into the system area
            _sectorsLeft = 0x10;
            _transferEvents = 0;
            PendingFlag = 0;
            _retries = 3;
            _state = 2;
            _command = 1;
            _data = _systemArea;
            _dataOffset = 0;
            _bios.ReadSector(_channel, _sector, _sectorBuffer);
            return;
        }
        if (!_cardLoaded)                      // +0x908 is always 1
        {
            _state = 1;
            _bios.CardLoad(_channel);
            return;
        }
        if (_command == 5) _command = 6;       // :109-112
        switch (_command)
        {
            case 2:
                _retries = 3;
                _state = 2;
                _command = 0;
                OperationResult = -4;
                _bios.ReadSector(_channel, _sector, _sectorBuffer);
                break;
            case 3:
            case 6:
                _retries = 3;
                _state = _command;
                _command = 0;
                _data.AsSpan(_dataOffset, SectorBytes).CopyTo(_sectorBuffer);
                OperationResult = -5;
                _bios.WriteSector(_channel, _sector, _sectorBuffer);
                break;
            default:
                Idle();
                break;
        }
    }

    // func_8001F394 gMcTransferCallback: one sector finished. The first event after a transfer starts
    // still belongs to the _card_info that dispatched it.
    private void OnTransferDone()
    {
        _watchdog = 0;
        _idleErrors = 1;
        switch (_state)
        {
            case 1:
                return;
            case 2:
                if (++_transferEvents == 1) return;
                _sectorBuffer.CopyTo(_data, _dataOffset);
                _dataOffset += SectorBytes;
                _retries = 3;
                _sector++;
                if (--_sectorsLeft <= 0)
                {
                    if (_command == 1) _command = 0;
                    OperationResult = _channel;
                    Idle();
                    return;
                }
                _bios.ReadSector(_channel, _sector, _sectorBuffer);
                return;
            case 3:
            case 6:
                if (++_transferEvents == 1) return;
                if (--_sectorsLeft <= 0)
                {
                    if (_state == 6)
                    {
                        _sector = _fileSlot;   // the directory frame goes last, as a mode-3 write
                        _sectorsLeft = 1;
                        _transferEvents = 0;
                        PendingFlag = 0;
                        _command = 3;
                        _data = _systemArea;
                        _dataOffset = _fileSlot * SectorBytes;
                    }
                    else OperationResult = _channel;
                    Idle();
                    return;
                }
                _retries = 3;
                _sector++;
                _dataOffset += SectorBytes;
                _data.AsSpan(_dataOffset, SectorBytes).CopyTo(_sectorBuffer);
                _bios.WriteSector(_channel, _sector, _sectorBuffer);
                return;
            default:
                Idle();
                return;
        }
    }

    // func_8001F968 gMcRetryTimeoutB (0x8000) and func_8001F818 gMcRetryTimeoutA (0x100). They differ
    // only in testing the write retry counter with > 0 and != 0; it runs from 3 to 0, so both agree.
    private void OnTransferError()
    {
        _watchdog = 0;
        if (_state is 2 or 3 or 6)
        {
            if (_retries > 0)
            {
                _retries--;
                if (_state == 2) _bios.ReadSector(_channel, _sector, _sectorBuffer);
                else _bios.WriteSector(_channel, _sector, _sectorBuffer);
                return;
            }
            PendingFlag = 1;
            OperationResult = -3;
            Fail();
            return;
        }
        PendingFlag = 1;
        Fail(forgetCard: false);
    }

    // func_8001F784 gMcAbortCallback.
    private void OnTransferAborted()
    {
        _watchdog = 0;
        _idleErrors = 1;
        bool transferring = _state is 2 or 3 or 6;
        if (transferring) PendingFlag = 1;
        Fail(forgetCard: transferring);
    }

    // func_8001FD28 gMcCardEventDone: a new card, or _card_load found no format.
    private void OnNewCard()
    {
        _watchdog = 0;
        _idleErrors = 1;
        switch (_state)
        {
            case 2:
            case 3:
            case 6:
                OperationResult = -3;
                PendingFlag = 1;
                Fail();
                break;
            case 1:
                OperationResult = -1;
                if (_command == 5)             // a staged format may write to this card
                {
                    _cardLoaded = true;
                    _command = 6;
                }
                else _command = 0;
                Idle();
                break;
            case 4:
                Idle();
                break;
            default:
                OperationResult = -2;
                _command = 0;
                _state = 4;
                _cardLoaded = false;
                _bios.AllowNewCard();          // func_8008D690 gApplyBiosStateValue
                _bios.WriteSector(_channel, 0x3F, ReadOnlyMemory<byte>.Empty);
                break;
        }
    }

    // func_8001FF44 gMcErrorCallbackB (0x8000) and func_8001FE40 gMcErrorCallbackA (0x100). Only B
    // changes the result while a card is being loaded (state 1).
    private void OnServiceError(bool writeError)
    {
        _watchdog = 0;
        PendingFlag = 1;
        if (_state == 0 && _idleErrors > 0)
        {
            _idleErrors--;
            _bios.CardInfo(_channel);
            return;
        }
        if (_state == 0) _idleErrors = 1;
        if (_state != 1 || writeError) OperationResult = -3;
        Fail();
    }

    // func_80020024 gMcWatchdogTick (gMcWatchdogTick.c:48-61, asm/us/main.s:19363-19400):
    // increments +0x1BB0 against 0x3D, resets on timeout, then unconditionally chains to savedCallback (+0x8CC).
    private void OnWatchdog(bool invokeSavedVSyncCallback)
    {
        if (_watchdog++ >= 0x3D)
        {
            _watchdog = 0;
            OperationResult = -3;
            PendingFlag = 1;
            Fail();
        }
        if (invokeSavedVSyncCallback) _savedVSyncCallback?.Invoke();
    }
}
