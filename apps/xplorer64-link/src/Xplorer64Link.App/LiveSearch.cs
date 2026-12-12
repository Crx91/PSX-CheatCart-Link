using System.Diagnostics;
using XplorerLink;
using XplorerLink.App;

namespace Xplorer64Link.App;

/// <summary>What the live search needs from the main window: the connected client, one action at a time, progress and status.</summary>
internal interface ILinkHost
{
    /// <summary>Runs work on the connected client (busy, cancel, errors handled); null if it did not finish.</summary>
    Task<T?> RunAsync<T>(IWin32Window owner, string activity, Func<Xplorer64Client, CancellationToken, T> work) where T : class;

    /// <summary>The main window's progress bar.</summary>
    FireProgress Progress { get; }

    /// <summary>Status line; <paramref name="log"/>: also a line in the log.</summary>
    void Status(string text, bool log);
}

/// <summary>
/// Live cheat search on the main window, with the buttons of Xplorer Link's "Search Operation":
/// install the experimental in-game link in the menu, start a game, Begin (read RAM once), then
/// Greater / Less / Equal / Different / Value / Ranged round by round. Right-click a possibility to
/// set its value in the running game or copy it as a code line, as in Xplorer Link. The search is kept in
/// %APPDATA%\Xplorer64Link\search, so it survives closing the program.
/// </summary>
internal sealed class LiveSearch
{
    private static readonly string SearchDir = Path.Combine(Settings.Dir, "search");
    private const int MaxShown = 2000;

    /// <summary>The search buttons, as in Xplorer Link, and the filter each one applies.</summary>
    private static readonly (string Text, string Filter, string Tip)[] SearchChoices =
    [
        ("Greater", "inc", "Keep the addresses whose value went up since the last step"),
        ("Less", "dec", "Keep the addresses whose value went down since the last step"),
        ("Equal", "same", "Keep the addresses whose value did not change"),
        ("Different", "changed", "Keep the addresses whose value changed"),
        ("Value", "eq", "Keep the addresses that now have a value you enter (also without Begin)"),
        ("Ranged", "range", "Keep the addresses whose value is now within a range you enter (also without Begin)"),
    ];

    private readonly Form _owner;
    private readonly ILinkHost _host;

    private readonly FireButton _installButton = new() { Text = "Install link" };
    private readonly FireButton _testButton = new() { Text = "Test link" };
    private readonly Label _linkLabel = Lbl("In-game link: not installed (or not checked yet)");

    private readonly FireButton _beginButton = new() { Text = "Begin", Width = 90 };
    private readonly FireButton _clearButton = new() { Text = "Clear", Width = 90 };
    private readonly ComboBox _sizeBox = Combo(80, "8 bit", "16 bit", "32 bit");
    private readonly TextBox _possibilities = new()
    {
        ReadOnly = true, Width = 90, BackColor = Theme.Field, ForeColor = Theme.Accent,
        BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right,
    };
    private readonly FireButton[] _searchButtons = SearchChoices.Select(c => new FireButton { Text = c.Text, Width = 90 }).ToArray();
    private readonly TextBox _startBox = Field(90, "80000000");
    private readonly TextBox _lengthBox = Field(60, "4M");
    private readonly FireButton _refreshButton = new() { Text = "Refresh values", Width = 120 };
    private readonly Label _roundLabel = new() { AutoSize = false, AutoEllipsis = true, BackColor = Color.Transparent, ForeColor = Theme.Accent };

    private readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, OwnerDraw = true, HideSelection = false, MultiSelect = false,
        BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 9.5f),
    };

    private readonly ContextMenuStrip _listMenu = new();
    private readonly ToolTip _tips = new();

    private CheatSearch? _search;
    private bool _busy;

    public LiveSearch(Form owner, ILinkHost host)
    {
        _owner = owner;
        _host = host;
        _sizeBox.SelectedIndex = 0;
        _linkLabel.ForeColor = Theme.Accent;
        _linkLabel.AutoSize = false;
        _linkLabel.AutoEllipsis = true;

        _tips.SetToolTip(_installButton, "Install the link in the Xplorer menu: allows cheat searching in game.");
        _tips.SetToolTip(_testButton, "Check that the link answers in game.");
        _tips.SetToolTip(_beginButton, "Start a new search: read all of the RAM range once (4 MB: about 3.5 minutes; " +
                                       "the game stops for moments meanwhile). Every address is a possibility then.");
        _tips.SetToolTip(_clearButton, "Throw the current search away (nothing is read). Then Begin, or Value / Ranged straight away");
        _tips.SetToolTip(_sizeBox, "Size of the value you look for (applies to the next Begin, Value or Ranged)");
        _tips.SetToolTip(_possibilities, "Addresses left");
        _tips.SetToolTip(_startBox, "Start of the RAM range Begin reads (hex, 80000000-807FFFFF)");
        _tips.SetToolTip(_lengthBox, "Length of the RAM range: bytes, or with K / M (4M = all of the standard RAM, 8M with the Expansion Pak)");
        _tips.SetToolTip(_refreshButton, "Read the values again without dropping any.");
        for (int i = 0; i < _searchButtons.Length; i++)
        {
            var choice = SearchChoices[i];
            _tips.SetToolTip(_searchButtons[i], choice.Tip);
            _searchButtons[i].Click += async (_, _) => await SearchAsync(choice.Text, choice.Filter);
        }

        _installButton.Click += async (_, _) => await InstallAsync();
        _testButton.Click += async (_, _) => await TestAsync();
        _beginButton.Click += async (_, _) => await BeginAsync();
        _clearButton.Click += (_, _) => ClearSearch();
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        var setItem = _listMenu.Items.Add("Set Value...", null, async (_, _) => await SetValueAsync());
        _listMenu.Items.Add("Copy Code", null, (_, _) => CopyCode());
        _listMenu.Items.Add("Copy Address", null, (_, _) => CopyAddress());
        _listMenu.Opening += (_, e) =>
        {
            if (Selected is null) { e.Cancel = true; return; }
            setItem.Enabled = !_busy;
        };
        _list.ContextMenuStrip = _listMenu;
        _list.DoubleClick += async (_, _) => { if (!_busy) await SetValueAsync(); };
        _sizeBox.SelectedIndexChanged += (_, _) =>
        {
            if (_search is not null && _search.Info.Size != SelectedSize) _host.Status("The size applies to the next Begin, Value or Ranged.", false);
        };
    }

    /// <summary>The possibilities list; right-click a line for Set Value / Copy Code.</summary>
    public void PlaceList(Control parent, int x, int y, int width, int height, DrawListViewColumnHeaderEventHandler drawHeader)
    {
        _list.SetBounds(x, y, width, height);
        _list.Columns.Add("Address", 110);
        _list.Columns.Add("Hex", 90);
        _list.Columns.Add("Decimal", 100);
        _list.Columns.Add("Code", _list.ClientSize.Width - 300);
        _list.DrawColumnHeader += drawHeader;
        _list.DrawItem += (_, e) => e.DrawDefault = true;
        _list.DrawSubItem += (_, e) => e.DrawDefault = true;
        _tips.SetToolTip(_list, "The addresses left. Right-click one to set its value in the game or copy its code; double-click to set the value.");
        parent.Controls.Add(_list);
    }

    /// <summary>The "Search Operation" group, laid out as in Xplorer Link (624 x 136).</summary>
    public void PlaceSearchGroup(FireGroup g)
    {
        AddTo(g, _beginButton, 14, 26);
        AddTo(g, Lbl("Size"), 126, 31);
        AddTo(g, _sizeBox, 162, 28);
        AddTo(g, _clearButton, 314, 26);      // above Different, as in Xplorer Link
        AddTo(g, Lbl("Possibilities"), 418, 31);
        AddTo(g, _possibilities, 512, 28);
        for (int i = 0; i < _searchButtons.Length; i++)
            AddTo(g, _searchButtons[i], 14 + i * 100, 62);
        AddTo(g, Lbl("RAM from"), 14, 103);
        AddTo(g, _startBox, 76, 100);
        AddTo(g, Lbl("length"), 176, 103);
        AddTo(g, _lengthBox, 222, 100);
        AddTo(g, _refreshButton, 314, 98);
        _roundLabel.SetBounds(444, 103, 170, 18);
        g.Controls.Add(_roundLabel);
    }

    /// <summary>Install / Test link and the link state, in a row of the Control group.</summary>
    public void PlaceLinkRow(FireGroup g, int y)
    {
        AddTo(g, _installButton, 14, y);
        AddTo(g, _testButton, 134, y);
        _linkLabel.SetBounds(254, y + 5, 360, 20);
        g.Controls.Add(_linkLabel);
    }

    /// <summary>Loads the last search (after the controls are placed).</summary>
    public void LoadLast()
    {
        try
        {
            if (File.Exists(Path.Combine(SearchDir, CheatSearch.StateFile))) _search = CheatSearch.Load(SearchDir);
        }
        catch (Exception e) { _host.Status($"The last search could not be loaded: {e.Message}", true); }
        if (_search is not null) _sizeBox.SelectedIndex = _search.Info.Size == 4 ? 2 : _search.Info.Size - 1;
        ShowCandidates();
    }

    private static Label Lbl(string text) => new() { Text = text, AutoSize = true, BackColor = Color.Transparent, ForeColor = Theme.Text };

    private static TextBox Field(int width, string text) => new()
    {
        Width = width, Text = text, BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Consolas", 9.5f),
    };

    private static ComboBox Combo(int width, params string[] items)
    {
        var c = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = width, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Field, ForeColor = Theme.Text,
        };
        c.Items.AddRange(items);
        return c;
    }

    private static void AddTo(Control parent, Control c, int x, int y)
    {
        c.Location = new Point(x, y);
        parent.Controls.Add(c);
    }

    private int SelectedSize => _sizeBox.SelectedIndex == 2 ? 4 : _sizeBox.SelectedIndex + 1;

    /// <summary>Enables the controls; called by the main window whenever its busy state changes.</summary>
    public void UpdateUi(bool busy)
    {
        _busy = busy;
        bool idle = !busy;
        _installButton.Enabled = _testButton.Enabled = _beginButton.Enabled = idle;
        _sizeBox.Enabled = _startBox.Enabled = _lengthBox.Enabled = idle;
        bool started = _search is not null;
        _clearButton.Enabled = idle && started;
        for (int i = 0; i < _searchButtons.Length; i++)
            _searchButtons[i].Enabled = idle && (started || CheatSearch.FilterNeedsValue(SearchChoices[i].Filter));
        _refreshButton.Enabled = idle && started && _search!.Info.Round > 0;
    }

    private void ShowCandidates()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        if (_search is { } s)
        {
            string fmt = "X" + s.Info.Size * 2;
            foreach (var (a, v) in s.Candidates(MaxShown))
                _list.Items.Add(new ListViewItem([$"{a:X8}", v.ToString(fmt), v.ToString(), string.Join("  ", s.CodeLines(a, v))]) { Tag = a });
            string range = $"{s.Info.Start:X8}h-{s.Info.Start + (uint)s.Info.Length - 1:X8}h, {s.Info.Size * 8}-bit values";
            _roundLabel.Text = s.Info.Round == 0 ? "Begun" : $"Step {s.Info.Round}: {s.Info.LastFilter}";
            _tips.SetToolTip(_roundLabel, s.Info.Round == 0
                ? $"Begun ({range}): every address is a possibility. Change the value in the game, then Greater, Less, ..."
                : $"Step {s.Info.Round} ({s.Info.LastFilter}), {range}" + (s.Count > MaxShown ? $"; the list shows the first {MaxShown:N0}" : ""));
            _possibilities.Text = s.Count.ToString("N0");
        }
        else
        {
            _roundLabel.Text = "";
            _possibilities.Text = "";
        }
        _list.EndUpdate();
        UpdateUi(_busy);
    }

    private (uint Address, uint Value)? Selected =>
        _list.SelectedItems.Count == 1 && _search is not null
            ? ((uint)_list.SelectedItems[0].Tag!, Convert.ToUInt32(_list.SelectedItems[0].SubItems[2].Text))
            : null;

    private void CopyCode()
    {
        if (Selected is not { } sel || _search is null) return;
        Clipboard.SetText(string.Join(Environment.NewLine, _search.CodeLines(sel.Address, sel.Value)));
        _host.Status("Code copied: add it as a cheat in the code list (Code list, then Flash to cartridge).", false);
    }

    private void CopyAddress()
    {
        if (Selected is not { } sel) return;
        Clipboard.SetText($"{sel.Address:X8}");
        _host.Status($"Address {sel.Address:X8} copied.", false);
    }

    private async Task<T?> RunAsync<T>(string activity, Func<Xplorer64Client, CancellationToken, T> work) where T : class
    {
        try { return await _host.RunAsync(_owner, activity, work); }
        finally { _host.Progress.Value = 0; }
    }

    private void Say(string text) => _host.Status(text, true);

    private async Task InstallAsync()
    {
        var installed = await RunAsync("Install the in-game link", (c, ct) => { c.InstallInGameLink(ct); return "ok"; });
        if (installed is null) { _linkLabel.Text = "In-game link: not installed"; return; }
        _linkLabel.Text = "In-game link: menu patched, start the game now";
        var report = await RunAsync("Waiting for the game start (start it with at least one cheat on)",
            (c, ct) => c.WaitForGameStartReport(300000, ct));
        if (report is null) { _linkLabel.Text = "In-game link: no game start seen"; return; }
        _linkLabel.Text = report.Status == 0 ? "In-game link: active in the game" : "In-game link NOT active: " + report.Describe();
        Say(report.Status == 0
            ? "The game runs with the in-game link. Go where the value can change, then Begin (or Value / Ranged)."
            : $"Game start: {report.Describe()}.");
    }

    private async Task TestAsync()
    {
        var sw = Stopwatch.StartNew();
        var r = await RunAsync("Test the in-game link", (c, ct) =>
        {
            byte a = c.AttachInGame(ct);
            if (a == Xplorer64Client.InGameAnswer) c.StopReader(ct);
            return (object)a;
        });
        if (r is not byte answer) return;
        if (answer == Xplorer64Client.InGameAnswer)
        {
            _linkLabel.Text = "In-game link: active in the game";
            Say($"The in-game link answered in {sw.ElapsedMilliseconds} ms; the game runs on.");
        }
        else
        {
            _linkLabel.Text = answer == Xplorer64Client.PingAnswer ? "In the menu: Install link, then start a game" : $"Unknown answer {answer:X2}h";
            Say(answer == Xplorer64Client.PingAnswer ? "The N64 is in the Xplorer menu." : $"Unknown answer {answer:X2}h.");
        }
    }

    private Progress<long> ReadProgress(long total, string what)
    {
        var bar = _host.Progress;
        bar.Maximum = (int)Math.Max(1, total / 1024);
        bar.Value = 0;
        var sw = Stopwatch.StartNew();
        return new Progress<long>(done =>
        {
            bar.Value = (int)Math.Min(bar.Maximum, done / 1024);
            double rate = done / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            string left = rate > 0 && done < total ? $", about {TimeSpan.FromSeconds((total - done) / rate):m\\:ss} left" : "";
            _host.Status($"{what}: {done / 1024:N0} of {total / 1024:N0} KB ({rate / 1024:F1} KB/s{left})", false);
        });
    }

    /// <summary>The RAM range from the boxes, or null (and a message) when it is not valid.</summary>
    private (uint Start, int Length)? RangeFromBoxes()
    {
        try
        {
            uint start = Convert.ToUInt32(_startBox.Text.Trim().Replace("0x", "").TrimEnd('h', 'H'), 16);
            int length = (int)CheatSearch.ParseSize(_lengthBox.Text);
            if ((start & 3) != 0 || (length & 3) != 0 || length <= 0 || length > 0x800000 || (start & 0xFF800000) != 0x80000000)
                throw new FormatException();
            return (start, length);
        }
        catch (Exception)
        {
            MessageBox.Show(_owner, "RAM from: a hex address 80000000-807FFFFF; length: bytes, or with K/M (e.g. 4M). Both multiples of 4.",
                _owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }
    }

    /// <summary>Asks before a current search with steps is dropped.</summary>
    private bool MayDropSearch(string what) =>
        _search is not { Info.Round: > 0 } s ||
        MessageBox.Show(_owner, $"{what}? The {s.Count:N0} possibilities after {s.Info.Round} step(s) are lost.", _owner.Text,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    /// <summary>Reads the whole RAM range of the boxes; null if cancelled or failed.</summary>
    private async Task<(uint Start, byte[] Data)?> ReadFullAsync(string activity)
    {
        if (RangeFromBoxes() is not (var start, var length)) return null;
        var progress = ReadProgress(length, "Reading the RAM");
        var reads = await RunAsync($"{activity}: read {length / 1024} KB at {start:X8}h",
            (c, ct) => c.ReadInGame([(start, length)], progress, ct));
        return reads is null ? null : (start, reads[0].Data);
    }

    private async Task BeginAsync()
    {
        if (!MayDropSearch("Begin a new search")) return;
        var sw = Stopwatch.StartNew();
        if (await ReadFullAsync("Begin") is not (var start, var data)) return;
        _search = CheatSearch.Create(SearchDir, start, data.Length, SelectedSize, data);
        ShowCandidates();
        Say($"Begun ({sw.Elapsed:m\\:ss}). Change the value in the game, then Greater, Less, Equal or Different.");
    }

    /// <summary>Clear: throws the current search away without reading anything. Asks first when it has had a step.</summary>
    private void ClearSearch()
    {
        if (_search is null || !MayDropSearch("Clear the search")) return;
        try { CheatSearch.Clear(SearchDir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _search = null;
        ShowCandidates();
        Say("Search cleared. Begin starts a new one; Value or Ranged start one straight away (without Begin).");
    }

    private async Task SearchAsync(string name, string filter)
    {
        uint? value = null, value2 = null;
        if (CheatSearch.FilterNeedsValue(filter))
        {
            int size = _search?.Info.Size ?? SelectedSize;
            using var dlg = new ValueDialog(CheatSearch.FilterNeedsSecondValue(filter), size);
            if (dlg.ShowDialog(_owner) != DialogResult.OK) return;
            value = dlg.A;
            if (CheatSearch.FilterNeedsSecondValue(filter)) value2 = dlg.B;
        }
        string what = value is null ? name : value2 is null ? $"{name} {value}" : $"{name} {value}-{value2}";

        IReadOnlyList<(uint Address, byte[] Data)> reads;
        long before;
        var sw = Stopwatch.StartNew();
        if (_search is not { } s)
        {
            // as Xplorer Link: Value / Ranged start a search without Begin (one full read instead of two)
            if (await ReadFullAsync(what) is not (var start, var data)) return;
            s = _search = CheatSearch.Create(SearchDir, start, data.Length, SelectedSize, data);
            before = s.Count;
            reads = [(start, data)];
        }
        else
        {
            var plan = s.ReadPlan();
            var progress = ReadProgress(plan.Sum(r => (long)r.Length), "Reading the possibilities");
            before = s.Count;
            var read = await RunAsync(what, (c, ct) => c.ReadInGame(plan, progress, ct));
            if (read is null) return;
            reads = read;
        }
        long left = s.Apply(filter, value, reads, value2);
        ShowCandidates();
        Say(left == 0
            ? $"{what}: no possibility left. The value may be stored another way (other size): Clear, then Begin again."
            : left <= 20
                ? $"{what}: {before:N0} → {left:N0} ({sw.Elapsed:m\\:ss}). Select one and Write a new value to check it in the game."
                : $"{what}: {before:N0} → {left:N0} ({sw.Elapsed:m\\:ss}). Change the value in the game again, then the next step.");
    }

    private async Task RefreshAsync()
    {
        if (_search is not { } s) return;
        var plan = s.ReadPlan();
        var progress = ReadProgress(plan.Sum(r => (long)r.Length), "Reading the possibilities");
        var reads = await RunAsync("Refresh the values", (c, ct) => c.ReadInGame(plan, progress, ct));
        if (reads is null) return;
        s.Refresh(reads);
        ShowCandidates();
        Say("Values read again (no possibility dropped).");
    }

    /// <summary>Set Value: writes a new value at the selected address in the running game.</summary>
    private async Task SetValueAsync()
    {
        if (Selected is not { } sel || _search is not { } s) return;
        uint v;
        using (var dlg = new ValueDialog("Set Value",
                   $"Write a new value at {sel.Address:X8}h ({s.Info.Size * 8} bit) in the running game now. " +
                   "The game can change it again later; to keep it, add the code to the code list.", sel.Value, s.Info.Size))
        {
            if (dlg.ShowDialog(_owner) != DialogResult.OK) return;
            v = dlg.A;
        }
        var bytes = s.ValueBytes(v);
        var ok = await RunAsync($"Write {Convert.ToHexString(bytes)}h at {sel.Address:X8}h",
            (c, ct) => { c.WriteInGame(sel.Address, bytes, ct); return "ok"; });
        if (ok is null) return;
        Say($"Written: {v} at {sel.Address:X8}h. Does the game show it? Right-click, Copy Code gives the code line "
            + $"({string.Join("  ", s.CodeLines(sel.Address, v))}).");
    }
}

/// <summary>Asks for one value (Value) or a range (Ranged), as in Xplorer Link.</summary>
internal sealed class ValueDialog : Form
{
    private readonly TextBox _a = new();
    private readonly TextBox? _b;
    private readonly Label _error = new() { AutoSize = false, BackColor = Color.Transparent, ForeColor = Color.FromArgb(255, 120, 90) };

    public uint A { get; private set; }
    public uint B { get; private set; }

    public ValueDialog(bool range, int size)
        : this(range ? "Ranged" : "Value",
               range ? "Keep the addresses whose value is now between these two values." : "Keep the addresses that now have this value.",
               range, null, size)
    {
    }

    /// <summary>Set Value: one value, filled in with the current one.</summary>
    public ValueDialog(string title, string text, uint current, int size) : this(title, text, false, current, size)
    {
    }

    private ValueDialog(string title, string message, bool range, uint? current, int size)
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9f);
        ForeColor = Theme.Text;
        BackColor = Theme.Back1;
        DoubleBuffered = true;

        uint max = size == 4 ? uint.MaxValue : (1u << (size * 8)) - 1;
        var text = new Label { Text = message, AutoSize = false, BackColor = Color.Transparent, ForeColor = Theme.TextDim };
        text.SetBounds(14, 14, 352, 48);
        Controls.Add(text);
        int y = 66;
        var tips = new ToolTip();
        TextBox AddField(string label, TextBox box)
        {
            var l = new Label { Text = label, AutoSize = false, BackColor = Color.Transparent, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft };
            l.SetBounds(14, y, 110, 24);
            box.SetBounds(126, y, 240, 24);
            box.BackColor = Theme.Field;
            box.ForeColor = Theme.Accent;
            box.BorderStyle = BorderStyle.FixedSingle;
            tips.SetToolTip(box, "Decimal (100), or hex as 0x64, $64 or 64h");
            Controls.Add(l);
            Controls.Add(box);
            y += 32;
            return box;
        }
        AddField(range ? "From" : "Value", _a);
        if (range) _b = AddField("To", new TextBox());
        if (current is { } cur)
        {
            _a.Text = cur.ToString();
            Shown += (_, _) => { _a.Focus(); _a.SelectAll(); };
        }

        _error.SetBounds(14, y + 4, 170, 34);
        var ok = new FireButton { Text = "OK", Width = 84 };
        var cancel = new FireButton { Text = "Cancel", Width = 84, DialogResult = DialogResult.Cancel };
        ok.Location = new Point(190, y + 6);
        cancel.Location = new Point(282, y + 6);
        ok.Click += (_, _) =>
        {
            if (!TryNumber(_a.Text, out var a) || a > max) { _error.Text = $"Enter a number from 0 to {max}."; return; }
            uint b = a;
            if (_b is not null && (!TryNumber(_b.Text, out b) || b > max)) { _error.Text = $"Enter a number from 0 to {max}."; return; }
            A = Math.Min(a, b);
            B = Math.Max(a, b);
            DialogResult = DialogResult.OK;
        };
        Controls.AddRange([_error, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;
        ClientSize = new Size(380, y + 50);
    }

    protected override void OnPaintBackground(PaintEventArgs e) => Theme.PaintBackground(e.Graphics, ClientRectangle);

    /// <summary>Parses "123", "0x7B", "$7B" or "7Bh".</summary>
    private static bool TryNumber(string s, out uint v)
    {
        s = s.Trim();
        var hex = System.Globalization.NumberStyles.HexNumber;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return uint.TryParse(s[2..], hex, inv, out v);
        if (s.StartsWith('$')) return uint.TryParse(s[1..], hex, inv, out v);
        if (s.EndsWith('h') || s.EndsWith('H')) return uint.TryParse(s[..^1], hex, inv, out v);
        return uint.TryParse(s, System.Globalization.NumberStyles.Integer, inv, out v);
    }
}
