using System.Security.Cryptography;
using System.Text;
using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The hub Save row from the main menu to the card sectors. Expectations are produced by the retail
/// machine code: tests/host/profile-save/profile_save_oracle.py runs SLUS_007.39 with the same pad
/// script and card (see its header for what it intercepts and how the card model behaves).
/// </summary>
public sealed class ProfileSaveFlowTests
{
    private const uint Up = 111, Down = 116, Left = 113, Right = 114, Enter = 36, Escape = 9, Q = 24,
        W = 25, S = 39, A = 38, D = 40, H = 43;

    /// <summary>The production card image with its writes recorded and optional write errors.</summary>
    private sealed class RecordingCard : IMemoryCardBios
    {
        private readonly MemoryCardImage _image;
        private int _failing;
        private (int Sector, ReadOnlyMemory<byte> Data)? _write;
        public readonly List<string> Writes = new();
        public RecordingCard(string? path, int failing) => (_image, _failing) = (new MemoryCardImage(path), failing);
        public bool CardInfo(int channel) => _image.CardInfo(channel);
        public bool CardLoad(int channel) => _image.CardLoad(channel);
        public bool ReadSector(int channel, int sector, Memory<byte> buffer) => _image.ReadSector(channel, sector, buffer);
        public void AllowNewCard() => _image.AllowNewCard();

        public bool WriteSector(int channel, int sector, ReadOnlyMemory<byte> buffer)
        {
            bool fail = !buffer.IsEmpty && _failing > 0;
            // A failing write never reaches the image: the empty write stands in for it.
            if (!_image.WriteSector(channel, sector, fail ? ReadOnlyMemory<byte>.Empty : buffer)) return false;
            if (!buffer.IsEmpty) _write = (sector, buffer);
            return true;
        }

        public (int Software, int Hardware) CompleteOperation()
        {
            var events = _image.CompleteOperation();
            if (_write is not { } write) return events;
            _write = null;
            if (_failing > 0)
            {
                _failing--;
                return (0, 0x8000);
            }
            Writes.Add($"{write.Sector:X}:{Sha(write.Data.Span)[..16]}");
            return events;
        }
    }

    private static string Sha(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static string Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(data).ToLowerInvariant();

    private static Dictionary<string, Dictionary<string, string>> Scenarios(string file)
    {
        var scenarios = new Dictionary<string, Dictionary<string, string>>();
        Dictionary<string, string>? current = null;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", file)))
        {
            if (line.StartsWith('#')) continue;
            string[] parts = line.Split(' ', 2);
            if (parts[0] == "scenario") scenarios[parts[1]] = current = new();
            else current![parts[0]] = parts.Length > 1 ? parts[1] : "";
        }
        return scenarios;
    }

    public static IEnumerable<object[]> ScenarioNames() =>
        Scenarios("profile-save.vectors").Keys.Select(name => new object[] { name });

    private static uint Key(string token) => token switch
    {
        "U" => Up, "D" => Down, "L" => Left, "R" => Right, "A" => Enter, "B" => Escape,
        "2U" => W, "2D" => S, "2L" => A, "2R" => D, "2A" => H,
        _ => throw new InvalidDataException(token),
    };

    private static void Frame(MenuFlow flow) => flow.AdvanceFrontEnd(1 / 60.0);

    /// <summary>Writes the starting card of a scenario to <paramref name="path"/>.</summary>
    private static string? InitialCard(string init, string path, Dictionary<string, Dictionary<string, string>> all, string archive)
    {
        if (init == "none") return null;
        string[] runs = init.Split(' ');
        byte[] image = new byte[MemoryCardImage.SizeBytes];
        if (runs[0].StartsWith('@'))
        {
            // Continues on the card another scenario saved, with single bytes flipped.
            Run(runs[0][1..], all, archive, path);
            image = File.ReadAllBytes(path);
            foreach (string flip in runs[1..])
                image[Convert.ToInt32(flip.Split(':')[0], 16)] ^= Convert.ToByte(flip.Split(':')[1], 16);
        }
        else if (init != "blank")
        {
            foreach (string run in runs)
                Convert.FromHexString(run.Split(':')[1]).CopyTo(image, Convert.ToInt32(run.Split(':')[0], 16));
        }
        File.WriteAllBytes(path, image);
        return path;
    }

    private static Dictionary<string, string> Run(string name, Dictionary<string, Dictionary<string, string>> all,
        string archive, string path)
    {
        var scenario = all[name];
        string? cardPath = InitialCard(scenario["init"], path, all, archive);
        var card = new RecordingCard(cardPath, int.Parse(scenario["failing"]));
        var flow = new MenuFlow(archive, SceneKind.Level, TextWriter.Null, TextWriter.Null, memoryCard: card);
        var trace = new List<string>();
        var messages = new List<string>();
        var draws = new List<string>();

        void Step()
        {
            Frame(flow);
            if (!flow.Saves.Active) return;
            var context = flow.Saves.Context;
            uint menu = flow.FrontEnd.ActiveMenu;
            string state = $"{(menu == PrecinctAssaultMenus.ProfileSave ? 's' : 'p')}{flow.FrontEnd.GetMenuByte(menu):X}" +
                $"{flow.FrontEnd.MenuDepth[0]}{flow.FrontEnd.UiHold}{flow.FrontEnd.UiInteractionEnabled}." +
                string.Concat(context.Slice(0x200, 8).ToArray().Select(b => b.ToString("X"))) +
                $".{context[0x922]:X}.{BitConverter.ToUInt16(context[0x942..]):X4}.{BitConverter.ToInt32(context[0x208..])}";
            if (trace.LastOrDefault() != state) trace.Add(state);
            draws.Clear();
            flow.Saves.Draw((text, x, y, colour, id, alignX, alignY, font) =>
            {
                int end = text.IndexOf((byte)0);
                draws.Add($"{x:X}:{y:X}:{colour:X}:{id:X}:{alignX:X}:{alignY:X}:{font:X}:{Hex(end < 0 ? text : text[..end])}");
                if (id != 0 && x == 0x57 && y is 0x5A or 0xA3 && messages.LastOrDefault() != $"{id:X4}") messages.Add($"{id:X4}");
            }, _ => 0);
        }

        foreach (uint key in scenario["players"] == "2" ? new[] { Down, Enter } : new[] { Down, Down, Enter }) flow.HandleKey(key);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        foreach (string token in scenario["script"].Split(' '))
        {
            if (int.TryParse(token, out int frames))
            {
                for (int i = 0; i < frames; i++) Step();
                continue;
            }
            flow.HandleKey(Key(token));
            for (int i = 0; i < 3; i++) Step();
        }
        Assert.Equal(MenuScreen.Save, flow.Screen);

        var saved = flow.Saves.Context;
        return new()
        {
            ["menu"] = $"{flow.FrontEnd.ActiveMenu:X8}",
            ["names"] = Hex(flow.FrontEnd.PlayerNameTable),
            ["messages"] = string.Join(' ', messages),
            ["state"] = $"{Hex(saved[0x200..0x20C])} {Hex(saved[0x920..0x948])}",
            ["draws"] = string.Join(' ', draws),
            ["trace"] = string.Join(' ', trace),
            ["record"] = Hex(saved.Slice(0x424 + saved[0x924] * 0x70, 0x70)),
            ["block"] = Sha(saved),
            ["writes"] = card.Writes.Count == 0 ? "-" : string.Join(' ', card.Writes),
            ["card"] = cardPath == null ? "none" : Sha(File.ReadAllBytes(cardPath)),
        };
    }

    private static void Compare(string name, string vectors, string archive, bool hashDraws)
    {
        var all = Scenarios(vectors);
        string path = Path.GetTempFileName();
        try
        {
            var actual = Run(name, all, archive, path);
            if (hashDraws) actual["draws"] = Sha(Encoding.ASCII.GetBytes(actual["draws"]));
            foreach (var (field, value) in actual) Assert.Equal($"{field} {all[name][field]}", $"{field} {value}");
        }
        finally { File.Delete(path); }
    }

    /// <summary>Without an archive: executable default texts, no icon.</summary>
    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void HubSaveMatchesTheRetailMachineCode(string name) =>
        Compare(name, "profile-save.vectors", "/nonexistent/CW/FE.MIS", hashDraws: false);

    /// <summary>With FE.MIS: disc names, disc texts and the "Cmic" card icon in the file header.</summary>
    [RetailFact]
    public void HubSaveWithTheDiscArchiveMatchesTheRetailMachineCode()
    {
        string archive = Path.Combine(Path.GetDirectoryName(TextureGoldenTests.FindRetailMis()!)!, "FE.MIS");
        foreach (string name in Scenarios("profile-save-disc.vectors").Keys)
            Compare(name, "profile-save-disc.vectors", archive, hashDraws: true);
    }

    /// <summary>gSaveSelectedProfileToCard.c:116-117 reads D_800A6FE0 at save time: the names typed on
    /// the setup screen are the bytes at +0x1C and +0x28 of record 0 in the stored file.</summary>
    [Fact]
    public void LauncherWritesTheEditedNameIntoTheCardFile()
    {
        string directory = Directory.CreateTempSubdirectory("fc-card").FullName;
        try
        {
            string path = Path.Combine(directory, "cards", "card1.mcr");
            var flow = MenuArchive.PrepareLaunch(Path.Combine(directory, "FE.MIS"), null, directory, TextWriter.Null,
                TextWriter.Null, directory, path).Flow;
            foreach (uint key in new[] { Down, Down, Enter, Down, Enter, Down, Enter, Up, Enter, Down, Down, Down, Enter })
                flow.HandleKey(key);
            Assert.Equal(MenuScreen.Save, flow.Screen);
            for (int i = 0; i < 90; i++) Frame(flow);
            Assert.False(File.Exists(path));                 // probing a missing card creates nothing
            flow.HandleKey(Up);                              // format prompt: Yes
            flow.HandleKey(Enter);
            Frame(flow);
            flow.HandleKey(Q);                               // refused while the card is being written
            Assert.Equal(MenuScreen.Save, flow.Screen);
            for (int i = 0; i < 90; i++) Frame(flow);
            flow.HandleKey(Enter);
            flow.HandleKey(Enter);
            for (int i = 0; i < 60; i++) Frame(flow);

            byte[] card = File.ReadAllBytes(path);
            Assert.Equal(MemoryCardImage.SizeBytes, card.Length);
            Assert.Equal("BASLUS-00739FCOPLAPD", Encoding.ASCII.GetString(card, 0x80 + 10, 20));
            const int record = 0x2000 + 0x424 - 0x20C;       // block 1, image offset of record 0
            Assert.Equal("Qlay 1\0", Encoding.ASCII.GetString(card, record + 0x1C, 7));
            Assert.Equal("Play 2\0", Encoding.ASCII.GetString(card, record + 0x28, 7));

            flow.HandleKey(Escape);
            Assert.Equal(MenuScreen.Hub, flow.Screen);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void AForeignFileIsReportedAndNeverWritten()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not a card");
            var errors = new StringWriter();
            var card = MemoryCardImage.Open(path, errors);
            Assert.Contains(path, errors.ToString());
            Assert.True(card.CardInfo(0));
            Assert.Equal((0x100, 0x100), card.CompleteOperation());   // timeout: the slot is empty
            Assert.Equal("not a card", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }
}
