using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PortIT.Mobile;

public partial class MainView : UserControl
{
    public sealed record WrestlerItem(string Id, string Name, string Badge, string Detail, bool Female, string[] Attires);

    public sealed class MeshItem : INotifyPropertyChanged
    {
        public MeshItem(string name, string material, string kind, int verts, int tris, bool variant)
        {
            Name = name;
            Material = material;
            Kind = kind;
            Variant = variant;
            CanRemove = kind is not ("body" or "head" or "face" or "eyes" or "mouth");
            Detail = $"{kind}  ·  {verts:N0} verts  ·  {tris:N0} tris" + (variant ? "  ·  alternate" : "");
            keep = !variant;
        }

        public string Name { get; }
        public string Material { get; }
        public string Kind { get; }
        public string Detail { get; }
        public bool Variant { get; }
        public bool CanRemove { get; }

        private bool keep;
        public bool Keep
        {
            get => keep;
            set
            {
                if (keep == value) return;
                keep = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Keep)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed record StyleOption(string Label, int Base) { public override string ToString() => Label; }
    public sealed record BudgetOption(string Label, int Pages) { public override string ToString() => Label; }
    public sealed record HdOption(string Label, int Width) { public override string ToString() => Label; }
    public sealed record SweatOption(string Label, int? Level) { public override string ToString() => Label; }
    public sealed record HairOption(string Label, string? Feel) { public override string ToString() => Label; }

    private static readonly StyleOption[] BodyStyles =
    {
        new("Heavyweight / All-rounder (John Cena)", 139),
        new("Heavyweight / Powerhouse (Batista)", 160),
        new("Heavyweight / Monster (Kane)", 107),
        new("Heavyweight / Brawler (Stone Cold)", 101),
        new("Heavyweight / Showman (The Rock)", 100),
        new("Super heavyweight / Giant (Big Show)", 125),
        new("Light heavyweight / Technician (Chris Jericho)", 104),
        new("Light heavyweight / Technician (Bret Hart)", 177),
        new("Cruiserweight / High-flyer (Rey Mysterio)", 123),
        new("Cruiserweight / High-flyer (Evan Bourne)", 265),
        new("Diva / All-rounder (Michelle McCool)", 182),
        new("Diva / Powerhouse (Beth Phoenix)", 224),
        new("Diva / High-flyer (Kelly Kelly)", 164),
        new("Like CM Punk", 131),
        new("Like Cody Rhodes", 205),
        new("Like Drew McIntyre", 278),
        new("Like Edge", 110),
        new("Like Randy Orton", 161),
        new("Like Shawn Michaels", 145),
        new("Like Triple H", 102),
        new("Like Undertaker", 103),
        new("Like Nikki Bella", 295),
        new("Like Brie Bella", 294),
        new("Like Natalya", 290),
        new("Like Mickie James", 143),
    };

    private static readonly HashSet<int> FemaleBases = new() { 182, 224, 164, 295, 294, 290, 143 };
    private static readonly string SettingsPath = Path.Combine(PortIT.Engine.Worker.LocalRoot, "android_settings.json");

    private readonly List<WrestlerItem> allWrestlers = new();
    private readonly ObservableCollection<WrestlerItem> shownWrestlers = new();
    private readonly ObservableCollection<MeshItem> meshes = new();

    private WrestlerItem? chosen;
    private string? lastModDir;
    private CancellationTokenSource? cts;
    private bool filling;

    private string Source => SrcAEW.IsChecked == true ? "aew" : "2k26";

    public MainView()
    {
        InitializeComponent();

        WrestlerList.ItemsSource = shownWrestlers;
        MeshList.ItemsSource = meshes;

        StyleBox.ItemsSource = BodyStyles;
        StyleBox.SelectedIndex = 0;

        BudgetBox.ItemsSource = new[]
        {
            new BudgetOption("Classic - 190 pages (every game version)", 190),
            new BudgetOption("Bigger - 500 pages (2048 KB builds)", 500),
            new BudgetOption("Full detail + HD texture pack (2.1.6+)", 1500),
        };
        BudgetBox.SelectedIndex = int.TryParse(LoadSetting("budget"), out int b) && b is >= 0 and <= 2 ? b : 0;

        HdBox.ItemsSource = new[]
        {
            new HdOption("2K - 2048 x 1024 (~6 MB)", 2048),
            new HdOption("4K - 4096 x 2048 (~22 MB)", 4096),
            new HdOption("8K - 8192 x 4096 (~90 MB)", 8192),
        };
        HdBox.SelectedIndex = int.TryParse(LoadSetting("hdsize"), out int hd) && hd is >= 0 and <= 2 ? hd : 1;

        SweatBox.ItemsSource = new[]
        {
            new SweatOption("Like the game", 77),
            new SweatOption("Dry - no shine", 0),
            new SweatOption("Extra oily", 140),
            new SweatOption("As the model has it", null),
        };
        SweatBox.SelectedIndex = 0;

        HairBox.ItemsSource = new[]
        {
            new HairOption("Off - hair stays still", null),
            new HairOption("Like the game", "natural"),
            new HairOption("Gentle", "gentle"),
            new HairOption("Loose", "loose"),
        };
        HairBox.SelectedIndex = 0;

        GameBox.Text = LoadSetting("game") ?? "/storage/emulated/0/Download/SvR2011";
        OutBox.Text = LoadSetting("out") ?? "/storage/emulated/0/Download/PortIT_Output";
        SetSource(LoadSetting("source") == "aew");
        UpdateSizeHints();

        // Wire events
        Src2K.Click += (_, _) => SetSource(false);
        SrcAEW.Click += (_, _) => SetSource(true);
        MaleChip.Click += (_, _) => SetFemale(false);
        FemaleChip.Click += (_, _) => SetFemale(true);
        SearchBox.TextChanged += (_, _) => FilterWrestlers();
        HeightCmBox.ValueChanged += (_, _) => UpdateSizeHints();
        WeightKgBox.ValueChanged += (_, _) => UpdateSizeHints();
        BudgetBox.SelectionChanged += (_, _) => SaveSetting("budget", BudgetBox.SelectedIndex.ToString());
        HdBox.SelectionChanged += (_, _) => SaveSetting("hdsize", HdBox.SelectedIndex.ToString());

        GameBrowse.Click += async (_, _) => { if (await PickFolderAsync("Select SvR 2011 game folder") is string p) { GameBox.Text = p; SaveSetting("game", p); } };
        SourceBrowse.Click += async (_, _) => { if (await PickFolderAsync("Select 2K/AEW source folder") is string p) SourceBox.Text = p; };
        OutBrowse.Click += async (_, _) => { if (await PickFolderAsync("Select output folder") is string p) { OutBox.Text = p; SaveSetting("out", p); } };

        LoadButton.Click += async (_, _) => await LoadListAsync();
        WrestlerList.SelectionChanged += async (_, _) => await ChooseWrestlerAsync(WrestlerList.SelectedItem as WrestlerItem);
        AttireBox.SelectionChanged += async (_, _) => { if (!filling && chosen != null) await InspectAsync(); };
        RefreshPreviewButton.Click += async (_, _) => await SourcePreviewAsync(null);
        PortButton.Click += async (_, _) => await PortAsync();
        InstallButton.Click += async (_, _) => await InstallAsync();
        CancelButton.Click += (_, _) => cts?.Cancel();
    }

    private void SetSource(bool aew)
    {
        Src2K.IsChecked = !aew;
        SrcAEW.IsChecked = aew;
        SourceBox.Text = LoadSetting(aew ? "aewPath" : "2kPath") ?? "/storage/emulated/0/Download/2KMods";
        SaveSetting("source", aew ? "aew" : "2k26");
        allWrestlers.Clear();
        shownWrestlers.Clear();
        CountText.Text = "nothing loaded";
    }

    private void SetFemale(bool female)
    {
        MaleChip.IsChecked = !female;
        FemaleChip.IsChecked = female;
        bool styleIsFemale = StyleBox.SelectedItem is StyleOption s && FemaleBases.Contains(s.Base);
        if (styleIsFemale != female)
            StyleBox.SelectedIndex = female ? 10 : 0;
    }

    private void UpdateSizeHints()
    {
        double cm = (double)(HeightCmBox.Value ?? 180m);
        int totalInches = (int)Math.Round(cm / 2.54);
        HeightHint.Text = $"= {totalInches / 12}' {totalInches % 12}\"";

        double kg = (double)(WeightKgBox.Value ?? 100m);
        WeightHint.Text = $"= {Math.Round(kg * 2.20462):0} lbs";
    }

    private void FilterWrestlers()
    {
        string q = SearchBox.Text?.Trim().ToLowerInvariant() ?? "";
        shownWrestlers.Clear();
        foreach (var w in allWrestlers.Where(w => q == "" || w.Name.ToLowerInvariant().Contains(q) || w.Id.ToLowerInvariant().Contains(q)))
            shownWrestlers.Add(w);
        CountText.Text = allWrestlers.Count == 0 ? "nothing loaded" : $"{shownWrestlers.Count} of {allWrestlers.Count}";
    }

    private async Task LoadListAsync()
    {
        string path = SourceBox.Text?.Trim().Trim('"') ?? "";
        if (!Directory.Exists(path) && !File.Exists(path))
        {
            Status("Folder or file not found: " + path);
            return;
        }
        SaveSetting(Source == "aew" ? "aewPath" : "2kPath", path);

        await RunWorkAsync("Scanning wrestlers...", async ct =>
        {
            var req = new JsonObject { ["command"] = "list", ["source"] = Source, ["path"] = path };
            var res = await RunEngineAsync(req, null, ct);

            allWrestlers.Clear();
            foreach (var w in res["wrestlers"]!.AsArray())
            {
                if (w is not JsonObject obj) continue;
                bool female = obj["female"]?.GetValue<bool>() ?? false;
                string[] attires = obj["attires"] is JsonArray arr
                    ? arr.Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToArray()
                    : Array.Empty<string>();
                string id = obj["id"]?.GetValue<string>() ?? "";
                string name = obj["name"]?.GetValue<string>() ?? id;
                string detail = Source == "aew"
                    ? $"attire {obj["attire"]?.GetValue<string>()}  ·  {id}"
                    : $"{attires.Length} attire(s)  ·  {obj["group"]?.GetValue<string>()}";
                allWrestlers.Add(new WrestlerItem(id, name, female ? "F" : "M", detail, female, attires));
            }
            FilterWrestlers();
            Status($"Loaded {allWrestlers.Count} wrestler(s). Tap one to inspect.");
        });
    }

    private async Task ChooseWrestlerAsync(WrestlerItem? w)
    {
        chosen = w;
        PortButton.IsEnabled = w != null;
        RefreshPreviewButton.IsEnabled = w != null;
        if (w == null) return;

        ChosenText.Text = $"{w.Name} ({(w.Female ? "Female" : "Male")})";
        SetFemale(w.Female);
        ModIdBox.Text = Regex.Replace(w.Name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        ModNameBox.Text = w.Name;

        filling = true;
        try
        {
            AttireBox.ItemsSource = w.Attires.Length > 0 ? w.Attires : new[] { "(default attire)" };
            AttireBox.SelectedIndex = 0;
        }
        finally { filling = false; }

        await InspectAsync();
    }

    private JsonObject BaseRequest(string command)
    {
        var req = new JsonObject
        {
            ["command"] = command,
            ["source"] = Source,
            ["path"] = SourceBox.Text?.Trim().Trim('"') ?? "",
            ["id"] = chosen!.Id,
        };
        if (Source == "2k26" && AttireBox.SelectedItem is string a && chosen.Attires.Contains(a))
            req["attire"] = a;
        return req;
    }

    private async Task InspectAsync()
    {
        if (chosen == null) return;
        await RunWorkAsync($"Inspecting {chosen.Name}...", async ct =>
        {
            var res = await RunEngineAsync(BaseRequest("inspect"), null, ct);
            meshes.Clear();
            if (res["meshes"] is JsonArray arr)
            {
                foreach (var item in arr)
                {
                    if (item is not JsonObject m) continue;
                    meshes.Add(new MeshItem(
                        m["name"]?.GetValue<string>() ?? "mesh",
                        m["material"]?.GetValue<string>() ?? "",
                        m["kind"]?.GetValue<string>() ?? "gear",
                        m["verts"]?.GetValue<int>() ?? 0,
                        m["tris"]?.GetValue<int>() ?? 0,
                        m["variant"]?.GetValue<bool>() ?? false));
                }
            }
            MeshCountText.Text = $"Meshes: {meshes.Count}";

            if (res["female"] is JsonNode fe && fe.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
            {
                bool isFem = fe.GetValue<bool>();
                SetFemale(isFem);
                ChosenText.Text = $"{chosen.Name} ({(isFem ? "Female" : "Male")})";
            }

            ShowPreview(res["preview"]?.GetValue<string>(), chosen.Name);
            Status($"Ready to port {chosen.Name}. Switch to Tab 2 for preview or Tab 3 to port.");
        });
    }

    private void OnShowMesh(object? sender, RoutedEventArgs e)
    {
        if (sender is Avalonia.Controls.Button btn && btn.Tag is string meshName)
            _ = SourcePreviewAsync(meshName);
    }

    private async Task SourcePreviewAsync(string? highlight)
    {
        if (chosen == null) return;
        await RunWorkAsync(highlight == null ? "Updating preview..." : $"Highlighting {highlight}...", async ct =>
        {
            var req = BaseRequest("source_preview");
            req["leave_out"] = ToJsonArray(meshes.Where(m => m.CanRemove && !m.Variant && !m.Keep).Select(m => m.Name));
            req["use"] = ToJsonArray(meshes.Where(m => m.Variant && m.Keep).Select(m => m.Material));
            if (!string.IsNullOrEmpty(highlight)) req["highlight"] = highlight;

            var res = await RunEngineAsync(req, null, ct);
            ShowPreview(res["preview"]?.GetValue<string>(), highlight == null ? chosen.Name : $"{chosen.Name} ({highlight})");
            Status("Preview updated.");
        });
    }

    private async Task PortAsync()
    {
        if (chosen == null) return;
        string game = GameBox.Text?.Trim().Trim('"') ?? "";
        string outDir = OutBox.Text?.Trim().Trim('"') ?? "";

        if (!File.Exists(Path.Combine(game, "pac", "ch", "ch104.pac")))
        {
            Status("SvR game folder must contain pac/ch/ch104.pac (stock templates).");
            ReportText.Text = "ERROR: Could not find pac/ch/ch104.pac inside:\n" + game;
            return;
        }

        SaveSetting("game", game);
        SaveSetting("out", outDir);

        var req = BaseRequest("port");
        req["game"] = game;
        req["out"] = outDir;
        req["female"] = FemaleChip.IsChecked == true;
        req["base"] = (StyleBox.SelectedItem as StyleOption)?.Base ?? 139;
        req["height_cm"] = (double)(HeightCmBox.Value ?? 180m);
        req["weight_kg"] = (double)(WeightKgBox.Value ?? 100m);
        req["budget"] = (BudgetBox.SelectedItem as BudgetOption)?.Pages ?? 190;
        req["hd_size"] = (HdBox.SelectedItem as HdOption)?.Width ?? 4096;
        req["face"] = FaceCheck.IsChecked == true;
        if (SweatBox.SelectedItem is SweatOption sw && sw.Level is int lv) req["sweat"] = lv;

        var hair = HairBox.SelectedItem as HairOption;
        req["moving_hair"] = hair?.Feel != null;
        if (hair?.Feel != null) req["hair_feel"] = hair.Feel;

        req["mod_id"] = (ModIdBox.Text ?? "").Trim();
        req["mod_name"] = (ModNameBox.Text ?? "").Trim();
        req["leave_out"] = ToJsonArray(meshes.Where(m => m.CanRemove && !m.Variant && !m.Keep).Select(m => m.Name));
        req["use"] = ToJsonArray(meshes.Where(m => m.Variant && m.Keep).Select(m => m.Material));

        var logBuf = new StringBuilder();
        ReportText.Text = $"Starting port for {chosen.Name}...\n";

        await RunWorkAsync($"Porting {chosen.Name}...", async ct =>
        {
            var res = await RunEngineAsync(req, line =>
            {
                logBuf.AppendLine(line);
                Dispatcher.UIThread.Post(() =>
                {
                    ReportText.Text = logBuf.ToString();
                    Status(line);
                });
            }, ct);

            lastModDir = res["out"]?.GetValue<string>();
            InstallButton.IsEnabled = !string.IsNullOrEmpty(lastModDir);

            var lines = res["report"] is JsonArray rep
                ? rep.Select(x => "• " + x?.GetValue<string>()).ToList()
                : new List<string>();
            ReportText.Text = string.Join("\n", lines);

            if (res["preview"]?.GetValue<string>() is string pv)
                ShowPreview(pv, $"{chosen.Name} (Ported)");

            Status($"Port complete: {lastModDir}");
        });
    }

    private async Task InstallAsync()
    {
        if (string.IsNullOrEmpty(lastModDir)) return;
        string game = GameBox.Text?.Trim().Trim('"') ?? "";
        string modId = Path.GetFileName(lastModDir.TrimEnd('/', '\\'));

        await RunWorkAsync("Installing mod to game folder...", async ct =>
        {
            var req = new JsonObject
            {
                ["command"] = "install",
                ["mod_dir"] = lastModDir,
                ["game"] = game,
                ["mod_id"] = modId,
            };
            var res = await RunEngineAsync(req, null, ct);
            string installed = res["installed"]?.GetValue<string>() ?? "";
            ReportText.Text += $"\n\nINSTALLED TO:\n{installed}";
            Status("Installed: " + installed);
        });
    }

    private void ShowPreview(string? path, string title)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        using var fs = File.OpenRead(path);
        PreviewImage.Source = new Avalonia.Media.Imaging.Bitmap(fs);
        PreviewEmpty.IsVisible = false;
        PreviewTitle.Text = title;
    }

        private async Task<JsonObject> RunEngineAsync(JsonObject req, Action<string>? progress, CancellationToken ct)
    {
        string json = req.ToJsonString();
        var result = await Task.Run(() =>
        {
            var worker = new PortIT.Engine.Worker(progress, ct);
            return worker.Run(JsonNode.Parse(json)!.AsObject());
        }, CancellationToken.None);


        ct.ThrowIfCancellationRequested();
        if (result["ok"]?.GetValue<bool>() != true)
            throw new InvalidOperationException(result["error"]?.GetValue<string>() ?? "Engine error.");
        return result;
    }

    private async Task RunWorkAsync(string status, Func<CancellationToken, Task> job)
    {
        cts?.Cancel();
        cts?.Dispose();
        var mine = cts = new CancellationTokenSource();
        BusyBar.IsVisible = true;
        CancelButton.IsEnabled = true;
        Status(status);

        try
        {
            await job(mine.Token);
        }
        catch (OperationCanceledException)
        {
            Status("Cancelled.");
        }
        catch (Exception ex)
        {
            Status("Error: " + ex.Message.Split('\n')[0]);
            ReportText.Text = "ERROR:\n" + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(cts, mine))
            {
                BusyBar.IsVisible = false;
                CancelButton.IsEnabled = false;
            }
        }
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return null;
            var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
            });
            if (picked.Count == 0) return null;

            string? local = picked[0].TryGetLocalPath();
            if (!string.IsNullOrEmpty(local) && Directory.Exists(local))
                return local.TrimEnd('/');

            // Convert Android SAF primary storage URI (content://.../tree/primary%3AFolder) to /storage/emulated/0/Folder
            string raw = Uri.UnescapeDataString(picked[0].Path.ToString());
            int idx = raw.IndexOf("primary:", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string rel = raw[(idx + "primary:".Length)..].TrimStart('/');
                return "/storage/emulated/0/" + rel;
            }
            return local;
        }
        catch
        {
            return null;
        }
    }

    private static JsonArray ToJsonArray(IEnumerable<string> items)
    {
        var arr = new JsonArray();
        foreach (var item in items) arr.Add(item);
        return arr;
    }

    private void Status(string text) => StatusText.Text = text;

    private static string? LoadSetting(string key)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SettingsPath))?.GetValueOrDefault(key); }
        catch { return null; }
    }

    private static void SaveSetting(string key, string value)
    {
        try
        {
            Dictionary<string, string> d;
            try { d = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SettingsPath)) ?? new(); }
            catch { d = new(); }
            d[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(d));
        }
        catch { }
    }
}
