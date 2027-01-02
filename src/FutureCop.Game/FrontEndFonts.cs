namespace FutureCop.Assets;

/// <summary>
/// Registered font banks and the retail selector state behind func_80048E28 gSelectFontBank
/// (gSelectFontBank.c:38-54) with the func_80048DEC gReloadDefaultFontBank reload
/// (gReloadDefaultFontBank.c:33-41). The bank count D_8009F364 is a plain global, so it is seedable
/// the way the retail harness fixtures seed it; <see cref="Load"/> sets it from the archive.
/// </summary>
public sealed class FrontEndFonts
{
    private readonly List<HudFont> _banks = new();
    public IReadOnlyList<HudFont> Banks => _banks;
    /// <summary>D_8009F364 gFontBankCount.</summary>
    public int Count { get; set; }
    /// <summary>D_8009F76C gCurrentFontBankIndex; signed, negative indices pass the retail guard.
    /// A plain global, so harness fixtures seed it the way the C harness seeds D_8009F76C.</summary>
    public int CurrentIndex { get; set; }
    /// <summary>D_8009F35C gFont modelled as its byte offset from D_800A19A0 (0x11C-byte entries).</summary>
    public int CurrentEntryOffset { get; private set; }
    public HudFont? CurrentFont => CurrentIndex >= 0 && CurrentIndex < _banks.Count ? _banks[CurrentIndex] : null;
    /// <summary>Host adapter for the func_80048BF8 gLoadFontAsset(0) upload on the reload path.</summary>
    public Action<int>? ReloadAsset { get; set; }

    // gSelectFontBank.c:38-54: any index below the count is accepted (there is no lower bound), the
    // rejection path writes nothing at all; the reload guard is index 0 with exactly one bank
    // (gReloadDefaultFontBank.c:35-38).
    public bool Select(int index)
    {
        if (index >= Count) return false;
        CurrentIndex = index;
        CurrentEntryOffset = unchecked(index * 0x11c);
        if (index == 0 && Count == 1) ReloadAsset?.Invoke(0);
        return true;
    }

    // gLoadQueuedAssets.c:169-173 and gRegisterFontBank.c:81-130: streamed Cfnt records register in
    // delivery order, at most four banks, and the first registration selects bank 0.
    public void Load(byte[] archive)
    {
        _banks.Clear();
        Count = 0;
        foreach (var bank in HudFont.AllFromBytes(archive))
        {
            if (Count >= 4) break;
            _banks.Add(bank);
            Count++;
            if (Count == 1) Select(0);
        }
    }
}
