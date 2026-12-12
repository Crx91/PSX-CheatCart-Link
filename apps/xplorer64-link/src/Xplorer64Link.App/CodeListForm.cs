using XplorerLink.App;

namespace Xplorer64Link.App;

/// <summary>
/// The Xplorer 64's game and code list from a ROM image: games and cheats on the left, the
/// selected item's name and codes on the right, editable. Changes stay on the PC: "Save ROM
/// image" writes a copy of the ROM with the new list; nothing is written to the cartridge here.
/// </summary>
internal sealed class CodeListForm : Form
{
    private readonly TreeView _tree = new()
    {
        BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
        HideSelection = false, FullRowSelect = true, ShowLines = false, Font = new Font("Segoe UI", 9.5f),
    };
    private readonly Label _nameLabel = Lbl("Name");
    private readonly TextBox _name = new()
    {
        BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 10f),
    };
    private readonly Label _nameInfo = Lbl("");
    private readonly Label _codesLabel = Lbl("Codes (one per line: AAAAAAAA VVVV)");
    private readonly TextBox _codes = new()
    {
        Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = false, AcceptsReturn = true,
        BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 10f),
    };
    private readonly Label _hint = Lbl("");
    private readonly FireButton _applyButton = new() { Text = "Apply", Width = 90 };
    private readonly FireButton _revertButton = new() { Text = "Undo edits", Width = 100 };

    private readonly Label _summary = new() { AutoSize = false, BackColor = Color.Transparent, ForeColor = Theme.Accent };
    private readonly Label _source = new() { AutoSize = false, BackColor = Color.Transparent, ForeColor = Theme.TextDim };
    private readonly FireButton _openButton = new() { Text = "Open ROM...", Width = 104 };
    private readonly FireButton _importButton = new() { Text = "Import text...", Width = 104 };
    private readonly FireButton _exportButton = new() { Text = "Export text...", Width = 104 };
    private readonly FireButton _saveButton = new() { Text = "Save ROM image...", Width = 130 };

    private readonly FireButton _addGameButton = new() { Text = "+ Game", Width = 70 };
    private readonly FireButton _addCheatButton = new() { Text = "+ Cheat", Width = 70 };
    private readonly FireButton _addHeadingButton = new() { Text = "+ Heading", Width = 80 };
    private readonly FireButton _deleteButton = new() { Text = "Delete", Width = 64 };
    private readonly FireButton _upButton = new() { Text = "▲", Width = 34 };
    private readonly FireButton _downButton = new() { Text = "▼", Width = 34 };
    private readonly FireButton _flashButton = new() { Text = "Flash to cartridge...", Width = 150 };
    private readonly ToolTip _tips = new();
    private readonly Func<IWin32Window, byte[], Task<bool>>? _flash;

    private CodeList? _list;
    private byte[]? _rom;            // the image the list came from: the base for Save ROM image
    private string _sourceName = "";
    private bool _dirty;
    private bool _loading;           // filling the editor: no "edited" marks
    private bool _editorEdited;
    private bool _flashing;

    /// <param name="flash">flashes an image to the connected cartridge (MainForm); null: no Flash button</param>
    public CodeListForm(Func<IWin32Window, byte[], Task<bool>>? flash = null)
    {
        _flash = flash;
        Text = "Xplorer 64 code list";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(900, 620);
        // not smaller than it opens: every button and the summary keep their room
        MinimumSize = SizeFromClientSize(ClientSize);
        Font = new Font("Segoe UI", 9f);
        ForeColor = Theme.Text;
        BackColor = Theme.Back1;
        DoubleBuffered = true;
        Icon = Theme.EmblemIcon();
        StartPosition = FormStartPosition.CenterParent;

        // file buttons on their own row at the left, so they never cover each other
        int x = 14;
        foreach (var b in new[] { _openButton, _importButton, _exportButton, _saveButton })
        {
            b.Location = new Point(x, 12);
            b.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            x += b.Width + 8;
        }
        _summary.SetBounds(14, 46, 872, 20);
        _source.SetBounds(14, 66, 872, 18);
        _summary.AutoEllipsis = _source.AutoEllipsis = true;
        _summary.Anchor = _source.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _tree.SetBounds(14, 92, 400, 472);
        _tree.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
        int bx = 14;
        foreach (var b in new[] { _addGameButton, _addCheatButton, _addHeadingButton, _deleteButton, _upButton, _downButton })
        {
            b.Location = new Point(bx, 574);
            b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            bx += b.Width + 4;
        }

        _nameLabel.Location = new Point(428, 92);
        _name.SetBounds(428, 112, 458, 24);
        _name.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _nameInfo.Location = new Point(428, 140);
        _nameInfo.ForeColor = Theme.TextDim;
        _codesLabel.Location = new Point(428, 166);
        _codes.SetBounds(428, 186, 458, 306);
        _codes.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _hint.SetBounds(428, 498, 458, 64);
        _hint.AutoSize = false;
        _hint.ForeColor = Theme.TextDim;
        _hint.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _applyButton.Location = new Point(428, 574);
        _revertButton.Location = new Point(524, 574);
        _applyButton.Anchor = _revertButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _flashButton.Location = new Point(886 - _flashButton.Width, 574);
        _flashButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _flashButton.Visible = flash is not null;

        Controls.AddRange([_summary, _source, _openButton, _importButton, _exportButton, _saveButton, _tree,
            _addGameButton, _addCheatButton, _addHeadingButton, _deleteButton, _upButton, _downButton,
            _nameLabel, _name, _nameInfo, _codesLabel, _codes, _hint, _applyButton, _revertButton, _flashButton]);

        _tips.SetToolTip(_saveButton, "Save a copy of the ROM image with this list (only the list area changes). Nothing is written to the cartridge.");
        _tips.SetToolTip(_flashButton, "Write this list to the connected Xplorer 64 (asks first; only the code list area is rewritten, then read back after RESET).");
        _tips.SetToolTip(_importButton, "Read a list from text (as Export text writes it, edited in a text editor). The ROM image stays the base.");
        _tips.SetToolTip(_exportButton, "Write the list as text: games, cheats, codes (encrypted codes with their decrypted form).");
        _tips.SetToolTip(_addHeadingButton, "A heading is a line without codes that groups the cheats below it.");
        _tips.SetToolTip(_name, "{Infinite } {Always } {Player} {Unlimited } {Activate } {Health} {Energy} {Lives} {Have } are one-byte words; <XX> is byte XXh. At most 32 characters.");

        _tree.BeforeSelect += (_, e) => { if (!ConfirmLeaveEdits()) e.Cancel = true; };
        _tree.AfterSelect += (_, e) => LoadEditor(e.Node);
        _name.TextChanged += (_, _) => Edited();
        _codes.TextChanged += (_, _) => Edited();
        _applyButton.Click += (_, _) => Apply();
        _revertButton.Click += (_, _) => LoadEditor(_tree.SelectedNode);
        _openButton.Click += (_, _) => OpenFile();
        _importButton.Click += (_, _) => ImportText();
        _exportButton.Click += (_, _) => Export();
        _saveButton.Click += (_, _) => SaveRom();
        _flashButton.Click += async (_, _) => await FlashToCartridgeAsync();
        _addGameButton.Click += (_, _) => AddGame();
        _addCheatButton.Click += (_, _) => AddCheat(heading: false);
        _addHeadingButton.Click += (_, _) => AddCheat(heading: true);
        _deleteButton.Click += (_, _) => DeleteSelected();
        _upButton.Click += (_, _) => MoveSelected(-1);
        _downButton.Click += (_, _) => MoveSelected(+1);
        LoadEditor(null);
        UpdateSummary();
    }

    private static Label Lbl(string text) => new() { Text = text, AutoSize = true, BackColor = Color.Transparent, ForeColor = Theme.Text };

    protected override void OnPaintBackground(PaintEventArgs e) => Theme.PaintBackground(e.Graphics, ClientRectangle);

    // ---------- loading ----------

    /// <summary>Shows the list of a ROM image; sourceName says where it came from.</summary>
    public void ShowRom(byte[] rom, string sourceName)
    {
        CodeList list;
        try { list = CodeList.FromRom(rom); }
        catch (FormatException e)
        {
            Error($"No code list found: {e.Message}");
            return;
        }
        _rom = rom;
        _list = list;
        _sourceName = sourceName;
        _source.Text = sourceName;
        SetDirty(false);
        RefreshTree(null);
    }

    /// <summary>Asks for a ROM image file and shows its list.</summary>
    public void OpenFile()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog
        {
            Title = "Open an Xplorer 64 ROM image",
            Filter = "ROM image (*.bin)|*.bin|All files (*.*)|*.*",
            InitialDirectory = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Settings.LastFolder = Path.GetDirectoryName(dlg.FileName);
        byte[] rom;
        try { rom = File.ReadAllBytes(dlg.FileName); }
        catch (IOException e) { Error(e.Message); return; }
        if (rom.Length != Xplorer64Client.RomSize)
        {
            Error($"{Path.GetFileName(dlg.FileName)} has {rom.Length:N0} bytes; an Xplorer 64 ROM image (Dump ROM) has {Xplorer64Client.RomSize:N0}.");
            return;
        }
        ShowRom(rom, dlg.FileName);
    }

    private void ImportText()
    {
        if (_rom is null || !ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog
        {
            Title = "Import a code list from text",
            Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*",
            InitialDirectory = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Settings.LastFolder = Path.GetDirectoryName(dlg.FileName);
        try
        {
            _list = CodeList.FromText(File.ReadAllText(dlg.FileName));
        }
        catch (Exception e) when (e is FormatException or IOException)
        {
            Error($"{Path.GetFileName(dlg.FileName)}: {e.Message}");
            return;
        }
        _source.Text = $"{_sourceName}  ·  list from {Path.GetFileName(dlg.FileName)}";
        SetDirty(true);
        RefreshTree(null);
        AppLog.Write($"Code list imported from {dlg.FileName}");
    }

    // ---------- tree ----------

    private void RefreshTree(object? select)
    {
        if (_list is null) return;
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        TreeNode? selected = null;
        foreach (var g in _list.Games)
        {
            var gn = new TreeNode(GameText(g)) { Tag = g, ForeColor = Theme.Accent };
            foreach (var c in g.Cheats)
            {
                var cn = new TreeNode(CheatText(c)) { Tag = c, ForeColor = c.IsHeading ? Theme.TextDim : Theme.Text };
                gn.Nodes.Add(cn);
                if (ReferenceEquals(c, select)) selected = cn;
            }
            _tree.Nodes.Add(gn);
            if (ReferenceEquals(g, select)) selected = gn;
        }
        _tree.EndUpdate();
        if (selected is not null)
        {
            selected.EnsureVisible();
            _tree.SelectedNode = selected;
        }
        else LoadEditor(null);
        UpdateSummary();
    }

    private static string GameText(CodeGame g) => $"{g.Name}  ({g.Cheats.Count(c => !c.IsHeading)})";
    private static string CheatText(Cheat c) => c.IsHeading ? $"— {c.Name} —" : c.Name;

    private void UpdateSummary()
    {
        if (_list is null) { _summary.Text = "No list: open a ROM image (from Dump ROM)."; UpdateUi(); return; }
        int cheats = _list.Games.Sum(g => g.Cheats.Count(c => !c.IsHeading));
        int size = SizeOf(_list);
        _summary.Text = $"{_list.Games.Count} games, {cheats} cheats  ·  {size:N0} of {CodeList.Capacity:N0} bytes" +
                        (size > CodeList.Capacity ? "  ·  TOO BIG" : "") + (_dirty ? "  ·  edited, not saved" : "");
        _summary.ForeColor = size > CodeList.Capacity ? Color.OrangeRed : Theme.Accent;
        UpdateUi();
    }

    private static int SizeOf(CodeList list) =>
        1 + list.Games.Sum(g => g.RawName.Length + 2 + g.Cheats.Sum(c => c.RawName.Length + 2 + 6 * c.Lines.Count));

    private void UpdateUi()
    {
        bool has = _list is not null;
        var tag = _tree.SelectedNode?.Tag;
        _importButton.Enabled = _rom is not null;
        _exportButton.Enabled = has;
        _saveButton.Enabled = has && _rom is not null;
        _flashButton.Enabled = has && _rom is not null && !_flashing;
        _addGameButton.Enabled = has;
        _addCheatButton.Enabled = _addHeadingButton.Enabled = tag is CodeGame or Cheat;
        _deleteButton.Enabled = _upButton.Enabled = _downButton.Enabled = tag is not null;
    }

    // ---------- editor ----------

    private void LoadEditor(TreeNode? node)
    {
        _loading = true;
        switch (node?.Tag)
        {
            case CodeGame g:
                _nameLabel.Text = "Game name";
                _name.Text = CodeList.NameEditText(g.RawName);
                _name.Enabled = true;
                _codes.Text = "";
                _codes.Enabled = false;
                _codesLabel.Text = "Codes: select a cheat";
                _hint.Text = $"{g.Cheats.Count(c => !c.IsHeading)} cheats, {g.Cheats.Count(c => c.IsHeading)} headings.";
                break;
            case Cheat c:
                _nameLabel.Text = c.IsHeading ? "Heading" : "Cheat name";
                _name.Text = CodeList.NameEditText(c.RawName);
                _name.Enabled = true;
                _codes.Text = string.Join(Environment.NewLine,
                    c.Lines.Select(l => l.IsEncrypted ? $"{l.RawText}   = {l.DecryptedText}" : l.RawText));
                _codes.Enabled = true;
                _codesLabel.Text = "Codes (one per line: AAAAAAAA VVVV)";
                _hint.Text = "Codes are stored as typed (plain GameShark form, e.g. 8013EFF1 0001). Encrypted factory codes " +
                             "show \"= decrypted\" after them; that part is ignored. No codes = a heading.";
                break;
            default:
                _nameLabel.Text = "Name";
                _name.Text = "";
                _codes.Text = "";
                _name.Enabled = _codes.Enabled = false;
                _hint.Text = _list is null ? "" : "Select a game or cheat to edit it.";
                break;
        }
        _loading = false;
        ShowNameInfo();
        SetEditorEdited(false);
        UpdateUi();
    }

    private void Edited()
    {
        if (_loading) return;
        ShowNameInfo();
        SetEditorEdited(true);
    }

    private void SetEditorEdited(bool edited)
    {
        _editorEdited = edited;
        _applyButton.Enabled = _revertButton.Enabled = edited;
    }

    private void ShowNameInfo()
    {
        if (!_name.Enabled) { _nameInfo.Text = ""; return; }
        try
        {
            var raw = CodeList.NameBytes(_name.Text);
            int shown = CodeList.NameText(raw).Length;
            _nameInfo.Text = $"{shown} of {CodeList.MaxNameLength} characters" + (raw.Length != shown ? $" ({raw.Length} bytes)" : "");
            _nameInfo.ForeColor = shown > CodeList.MaxNameLength || raw.Length > CodeList.MaxNameLength ? Color.OrangeRed : Theme.TextDim;
        }
        catch (FormatException e)
        {
            _nameInfo.Text = e.Message;
            _nameInfo.ForeColor = Color.OrangeRed;
        }
    }

    /// <summary>Takes the editor's name and codes into the list. False (with a message) if they are not valid.</summary>
    private bool Apply()
    {
        var node = _tree.SelectedNode;
        if (node is null || !_editorEdited) return true;
        byte[] raw;
        try { raw = CodeList.NameBytes(_name.Text); }
        catch (FormatException e) { Error(e.Message); return false; }
        if (raw.Length == 0) { Error("The name is empty."); return false; }
        if (raw.Length > CodeList.MaxNameLength || CodeList.NameText(raw).Length > CodeList.MaxNameLength)
        {
            Error($"The name is longer than {CodeList.MaxNameLength} characters: the Xplorer 64 menu cannot show it.");
            return false;
        }

        switch (node.Tag)
        {
            case CodeGame g:
                if (raw[0] == 0xFF) { Error("A game name may not start with {Have }: that byte ends the list."); return false; }
                g.RawName = raw;
                node.Text = GameText(g);
                break;
            case Cheat c:
                var lines = new List<CodeLine>();
                int n = 0;
                foreach (var line in _codes.Text.Split('\n'))
                {
                    n++;
                    if (line.Trim().Length == 0) continue;
                    try { lines.Add(CodeLine.Parse(line)); }
                    catch (FormatException e) { Error($"Code line {n}: {e.Message}"); return false; }
                }
                if (lines.Count > CodeList.MaxLines) { Error($"{lines.Count} code lines: at most {CodeList.MaxLines}."); return false; }
                c.RawName = raw;
                c.Lines.Clear();
                c.Lines.AddRange(lines);
                node.Text = CheatText(c);
                node.ForeColor = c.IsHeading ? Theme.TextDim : Theme.Text;
                if (node.Parent?.Tag is CodeGame pg) node.Parent.Text = GameText(pg);
                break;
        }
        SetDirty(true);
        LoadEditor(node);
        return true;
    }

    /// <summary>Before leaving an item with edits not applied: apply, discard or stay.</summary>
    private bool ConfirmLeaveEdits()
    {
        if (!_editorEdited) return true;
        var r = MessageBox.Show(this, "Apply the edits to this item first?", Text,
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) return Apply();
        SetEditorEdited(false);
        return true;
    }

    // ---------- structure ----------

    private (CodeGame? game, Cheat? cheat) Selection() => _tree.SelectedNode?.Tag switch
    {
        CodeGame g => (g, null),
        Cheat c => (_tree.SelectedNode!.Parent?.Tag as CodeGame, c),
        _ => (null, null),
    };

    private void AddGame()
    {
        if (_list is null || !ConfirmLeaveEdits()) return;
        var (game, _) = Selection();
        var g = new CodeGame(CodeList.NameBytes("New game"));
        int at = game is null ? _list.Games.Count : _list.Games.IndexOf(game) + 1;
        _list.Games.Insert(at, g);
        SetDirty(true);
        RefreshTree(g);
        _name.Focus();
        _name.SelectAll();
    }

    private void AddCheat(bool heading)
    {
        if (_list is null || !ConfirmLeaveEdits()) return;
        var (game, cheat) = Selection();
        if (game is null) return;
        if (game.Cheats.Count >= CodeList.MaxCheats) { Error($"A game has at most {CodeList.MaxCheats} cheats."); return; }
        var c = new Cheat(CodeList.NameBytes(heading ? "New heading" : "New cheat"), 0);
        int at = cheat is null ? game.Cheats.Count : game.Cheats.IndexOf(cheat) + 1;
        game.Cheats.Insert(at, c);
        SetDirty(true);
        RefreshTree(c);
        _name.Focus();
        _name.SelectAll();
    }

    private void DeleteSelected()
    {
        if (_list is null) return;
        var (game, cheat) = Selection();
        if (game is null) return;
        string what = cheat is null
            ? $"the game \"{game.Name}\" with its {game.Cheats.Count} cheats and headings"
            : $"\"{cheat.Name}\" from {game.Name}";
        if (MessageBox.Show(this, $"Delete {what}?\n\n(Only in this list on the PC; Save ROM image to keep the change.)",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        SetEditorEdited(false);
        object? next;
        if (cheat is null)
        {
            int i = _list.Games.IndexOf(game);
            _list.Games.RemoveAt(i);
            next = _list.Games.Count == 0 ? null : _list.Games[Math.Min(i, _list.Games.Count - 1)];
        }
        else
        {
            int i = game.Cheats.IndexOf(cheat);
            game.Cheats.RemoveAt(i);
            next = game.Cheats.Count == 0 ? game : game.Cheats[Math.Min(i, game.Cheats.Count - 1)];
        }
        SetDirty(true);
        RefreshTree(next);
    }

    private void MoveSelected(int step)
    {
        if (_list is null || !ConfirmLeaveEdits()) return;
        var (game, cheat) = Selection();
        if (game is null) return;
        if (cheat is null) Swap(_list.Games, game, step);
        else Swap(game.Cheats, cheat, step);
        SetDirty(true);
        RefreshTree((object?)cheat ?? game);

        static void Swap<T>(List<T> list, T item, int step)
        {
            int i = list.IndexOf(item), j = i + step;
            if (j < 0 || j >= list.Count) return;
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // ---------- saving ----------

    private void Export()
    {
        if (_list is null || !ConfirmLeaveEdits()) return;
        using var dlg = new SaveFileDialog
        {
            Title = "Export the code list as text",
            Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = $"xplorer64-codelist-{DateTime.Now:yyyyMMdd}.txt",
            InitialDirectory = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Settings.LastFolder = Path.GetDirectoryName(dlg.FileName);
        File.WriteAllText(dlg.FileName, $"; from {_sourceName}{Environment.NewLine}{_list.ToText()}");
        AppLog.Write($"Code list exported to {dlg.FileName}");
    }

    /// <summary>
    /// The ROM image with the current list: validated, read back and checked to differ from the
    /// base only in the list area. Null (with a message) if that fails.
    /// </summary>
    private byte[]? BuildImage()
    {
        if (_list is null || _rom is null) return null;
        var problems = _list.Validate();
        if (problems.Count > 0)
        {
            Error("The list cannot be used like this:\n\n" + string.Join("\n", problems.Take(12)) +
                  (problems.Count > 12 ? $"\n... and {problems.Count - 12} more" : ""));
            return null;
        }
        try
        {
            var rom = _list.ToRom(_rom);
            if (!CodeList.FromRom(rom).ToBytes().AsSpan().SequenceEqual(_list.ToBytes()))
                throw new FormatException("The new image does not read back the same list.");
            for (int i = 0; i < rom.Length; i++)
                if (rom[i] != _rom[i] && (i < CodeList.Offset || i >= CodeList.Offset + CodeList.Capacity))
                    throw new FormatException($"The new image differs outside the list area (at {i:X5}h).");
            return rom;
        }
        catch (FormatException e)
        {
            Error(e.Message);
            return null;
        }
    }

    private async Task FlashToCartridgeAsync()
    {
        if (_flash is null || _flashing || !ConfirmLeaveEdits()) return;
        var image = BuildImage();
        if (image is null) return;
        _flashing = true;
        UpdateUi();
        try
        {
            if (await _flash(this, image))
            {
                // the cartridge holds this list now: it is the new base
                _rom = image;
                _source.Text = $"On the cartridge since {DateTime.Now:yyyy-MM-dd HH:mm} (flashed)";
                _sourceName = _source.Text;
                SetDirty(false);
                AppLog.Write("Code list flashed to the cartridge");
            }
        }
        finally
        {
            _flashing = false;
            UpdateUi();
        }
    }

    private void SaveRom()
    {
        if (_list is null || _rom is null || !ConfirmLeaveEdits()) return;
        var rom = BuildImage();
        if (rom is null) return;
        using var dlg = new SaveFileDialog
        {
            Title = "Save ROM image with this code list",
            Filter = "ROM image (*.bin)|*.bin|All files (*.*)|*.*",
            FileName = $"xplorer64-edited-{DateTime.Now:yyyyMMdd-HHmm}.bin",
            InitialDirectory = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Settings.LastFolder = Path.GetDirectoryName(dlg.FileName);
        try
        {
            File.WriteAllBytes(dlg.FileName, rom);
            SetDirty(false);
            AppLog.Write($"ROM image with edited code list saved to {dlg.FileName}");
            MessageBox.Show(this, $"Saved: {dlg.FileName}\n\nOnly the code list area differs from the original image. " +
                                  "Nothing has been written to the cartridge.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error(e.Message);
        }
    }

    // ---------- helpers ----------

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        UpdateSummary();
    }

    private bool ConfirmDiscard()
    {
        if (!ConfirmLeaveEdits()) return false;
        if (!_dirty) return true;
        return MessageBox.Show(this, "The list has changes that are not saved in a ROM image. Discard them?", Text,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!ConfirmDiscard()) e.Cancel = true;
        base.OnFormClosing(e);
    }

    private void Error(string message) => MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
