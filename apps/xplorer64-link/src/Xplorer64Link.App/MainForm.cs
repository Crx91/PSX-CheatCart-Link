using System.Diagnostics;
using System.IO.Ports;
using XplorerLink;
using XplorerLink.App;

namespace Xplorer64Link.App;

/// <summary>
/// Main window, in the layout and theme of Xplorer Link: title, adapter row, the live search's
/// possibilities list, "Search Operation" and "Control" groups, and a small log below.
/// Built in code (no designer file).
/// </summary>
internal sealed class MainForm : Form, ILinkHost
{
    private const string AutoPort = "Auto";

    private readonly Panel _header = new() { BackColor = Color.Transparent };
    private readonly ComboBox _portBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = 90, FlatStyle = FlatStyle.Flat,
        BackColor = Theme.Field, ForeColor = Theme.Text,
    };
    private readonly FireButton _refreshButton = new() { Text = "↻", Width = 32 };
    private readonly FireButton _connectButton = new() { Text = "Connect" };
    private readonly Label _cartLabel = Lbl("Not connected");

    // small log: one line per action
    private readonly ListView _list = new()
    {
        View = View.Details,
        FullRowSelect = true,
        OwnerDraw = true,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Consolas", 8.5f),
    };

    // control
    private readonly FireButton _pingButton = new() { Text = "Ping" };
    private readonly FireButton _dumpButton = new() { Text = "Dump ROM" };
    private readonly FireButton _gameButton = new() { Text = "Dump game" };
    private readonly FireButton _listButton = new() { Text = "Code list" };
    private readonly LiveSearch _search;

    private readonly FireProgress _progress = new();
    private readonly FireButton _cancelButton = new() { Text = "Cancel", Enabled = false, Width = 80, Height = 24 };
    private readonly Label _status = Lbl("Ready");
    private readonly ToolTip _tips = new();

    private Xplorer64Client? _client;
    private CancellationTokenSource? _cts;
    private bool _busy;

    public MainForm()
    {
        Text = "Xplorer64 Link";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(660, 790);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Font = new Font("Segoe UI", 9f);
        ForeColor = Theme.Text;
        DoubleBuffered = true;
        BackColor = Theme.Back1;
        Icon = Theme.EmblemIcon();

        // header with the title
        _header.SetBounds(0, 0, 660, 96);
        _header.Paint += (_, e) =>
        {
            Theme.PaintTitle(e.Graphics, "PLORER 64 LINK", new RectangleF(0, 4, _header.Width, 66), 42f, emblemX: true);
            TextRenderer.DrawText(e.Graphics, "for the Xplorer 64 / Xploder 64 cartridge  ·  via LPTUSB", Font,
                new Rectangle(0, 77, _header.Width, 18), Theme.TextDim, TextFormatFlags.HorizontalCenter);
        };

        // connection row
        Place(Lbl("Adapter:"), 18, 104);
        Place(_portBox, 76, 101);
        Place(_refreshButton, 172, 100);
        Place(_connectButton, 210, 100);
        Place(_cartLabel, 330, 104);
        _cartLabel.ForeColor = Theme.Accent;

        // live search: possibilities (with the write row), Search Operation
        _search = new LiveSearch(this, this);
        _search.PlaceList(this, 18, 142, 624, 214, DrawListHeader);
        var searchGroup = new FireGroup { Title = "Search Operation" };
        searchGroup.SetBounds(18, 364, 624, 134);
        _search.PlaceSearchGroup(searchGroup);
        Controls.Add(searchGroup);

        // Control
        var control = new FireGroup { Title = "Control" };
        control.SetBounds(18, 506, 624, 100);
        AddTo(control, _pingButton, 14, 26);
        AddTo(control, _dumpButton, 134, 26);
        AddTo(control, _gameButton, 254, 26);
        AddTo(control, _listButton, 374, 26);
        _search.PlaceLinkRow(control, 62);
        Controls.Add(control);

        // small log
        _list.SetBounds(18, 614, 624, 104);
        _list.Columns.Add("Time", 70);
        _list.Columns.Add("Log", _list.ClientSize.Width - 70);   // fill: no blank header area
        _list.DrawColumnHeader += DrawListHeader;
        _list.DrawItem += (_, e) => e.DrawDefault = true;
        _list.DrawSubItem += (_, e) => e.DrawDefault = true;
        Controls.Add(_list);

        // progress + status
        _progress.SetBounds(18, 728, 534, 12);
        Controls.Add(_progress);
        Place(_cancelButton, 562, 722);
        _status.SetBounds(18, 750, 624, 34);
        _status.AutoSize = false;
        _status.ForeColor = Theme.TextDim;
        Controls.Add(_status);
        Controls.Add(_header);

        _tips.SetToolTip(_connectButton, "Open the LPTUSB adapter and check with a ping that an Xplorer 64 answers (N64 on, Xplorer 64 in its menu)");
        _tips.SetToolTip(_pingButton, "Send 'W' to the cartridge: an Xplorer 64 in its menu answers 36h (\"6\"). Reads nothing, writes nothing.");
        _tips.SetToolTip(_dumpButton, "Read the Xplorer 64's own ROM (256 KB, with your game list and codes) to a file. " +
                                      "Runs a small reader in N64 RAM; writes nothing to the cartridge. Needs adapter firmware LPTUSB9.");
        _tips.SetToolTip(_gameButton, "Dump the game cartridge plugged in behind the Xplorer 64 to a .z64 file (about 10 minutes for 8 MB). " +
                                      "The size is found by itself and the dump is checked with the header checksum. Reads only.");
        _tips.SetToolTip(_listButton, "Show the Xplorer 64's game and code list. Connected: reads it from the cartridge (about 20 s); " +
                                      "not connected: opens a ROM image file (from Dump ROM). Reads only.");
        _tips.SetToolTip(_refreshButton, "Look for COM ports again");

        _refreshButton.Click += (_, _) => FillPorts();
        _connectButton.Click += async (_, _) => await ToggleConnectAsync();
        _pingButton.Click += async (_, _) => await PingAsync();
        _dumpButton.Click += async (_, _) => await DumpRomAsync();
        _gameButton.Click += async (_, _) => await DumpGameAsync();
        _listButton.Click += async (_, _) => await ShowCodeListAsync();
        _cancelButton.Click += (_, _) => _cts?.Cancel();

        FillPorts();
        _search.LoadLast();
        UpdateUi();
    }

    private static Label Lbl(string text) => new() { Text = text, AutoSize = true, BackColor = Color.Transparent, ForeColor = Theme.Text };

    private void Place(Control c, int x, int y)
    {
        c.Location = new Point(x, y);
        Controls.Add(c);
    }

    private static void AddTo(Control parent, Control c, int x, int y)
    {
        c.Location = new Point(x, y);
        parent.Controls.Add(c);
    }

    protected override void OnPaintBackground(PaintEventArgs e) => Theme.PaintBackground(e.Graphics, ClientRectangle);

    private void DrawListHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        using (var b = new SolidBrush(Theme.HeaderBack)) e.Graphics.FillRectangle(b, e.Bounds);
        using (var p = new Pen(Color.FromArgb(150, Theme.Accent)))
            e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text, Font, Rectangle.Inflate(e.Bounds, -6, 0), Theme.Accent,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }

    private void SetStatus(string text)
    {
        _status.Text = text;
        AppLog.Write(text);
    }

    /// <summary>Adds a line to the activity list (newest at the bottom) and to the log.</summary>
    private void AddActivity(string text)
    {
        var item = new ListViewItem([DateTime.Now.ToString("HH:mm:ss"), text]);
        _list.Items.Add(item);
        item.EnsureVisible();
        AppLog.Write(text);
    }

    private void FillPorts()
    {
        var keep = _portBox.SelectedItem as string ?? Settings.LastPort;
        _portBox.Items.Clear();
        _portBox.Items.Add(AutoPort);
        foreach (var p in SerialPort.GetPortNames().Distinct().OrderBy(n => n.Length).ThenBy(n => n))
            _portBox.Items.Add(p);
        _portBox.SelectedItem = keep is not null && _portBox.Items.Contains(keep) ? keep : AutoPort;
    }

    private void UpdateUi()
    {
        bool connected = _client is not null;
        _portBox.Enabled = !_busy && !connected;
        _refreshButton.Enabled = !_busy && !connected;
        _connectButton.Enabled = !_busy;
        _connectButton.Text = connected ? "Disconnect" : "Connect";
        _pingButton.Enabled = !_busy && connected;
        _dumpButton.Enabled = !_busy && _client is { StableLink: true };
        _gameButton.Enabled = _dumpButton.Enabled;
        _listButton.Enabled = !_busy;
        _search.UpdateUi(_busy);   // also without a connection: the last search, copy codes
        _cancelButton.Enabled = _busy;
    }

    private void SetDisconnected(string label)
    {
        _client?.Dispose();
        _client = null;
        _cartLabel.Text = label;
    }

    private async Task ToggleConnectAsync()
    {
        if (_client is not null)
        {
            SetDisconnected("Not connected");
            SetStatus("Disconnected");
            UpdateUi();
            return;
        }

        var choice = _portBox.SelectedItem as string ?? AutoPort;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        SetStatus("Connecting...");
        try
        {
            _client = await Task.Run(() =>
            {
                var port = choice == AutoPort
                    ? LptUsbLink.FindAdapter() ?? throw new XplorerException("No LPTUSB adapter found. Is it plugged in, and is no other link program open?")
                    : choice;
                return Xplorer64Client.Connect(port, ct);
            }, ct);
            Settings.LastPort = _client.PortName;
            _cartLabel.Text = _client.ConnectedInGame ? "Xplorer 64 (game with in-game link)" : "Xplorer 64 (menu)";
            AddActivity(_client.ConnectedInGame
                ? $"Connected on {_client.PortName} (adapter {_client.AdapterFirmware}): a game with the in-game link answered"
                : $"Connected on {_client.PortName} (adapter {_client.AdapterFirmware}): ping answered {Xplorer64Client.PingAnswer:X2}h");
            SetStatus("Connected");
        }
        catch (Exception e)
        {
            _client = null;
            AddActivity($"Connect failed: {Message(e)}");
            ShowError(e);
        }
        finally
        {
            _busy = false;
            UpdateUi();
        }
    }

    private async Task PingAsync()
    {
        if (_client is null || _busy) return;
        var client = _client;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        _progress.Value = 0;
        _progress.Maximum = 1;
        SetStatus("Ping...");
        try
        {
            var sw = Stopwatch.StartNew();
            byte answer = await Task.Run(() =>
            {
                if (!client.StableLink) return client.Ping(ct);
                byte a = client.AttachInGame(ct);   // a ping; the in-game link's answer opens a session
                if (a == Xplorer64Client.InGameAnswer) client.StopReader(ct);   // let the game run on
                return a;
            }, ct);
            long ms = sw.ElapsedMilliseconds;
            _progress.Value = 1;
            AddActivity($"Ping: {answer:X2}h = {Xplorer64Client.DescribeAnswer(answer)}  ({ms} ms)");
            SetStatus(answer is Xplorer64Client.PingAnswer or Xplorer64Client.InGameAnswer ? "Ping OK" : $"Ping: unexpected answer {answer:X2}h");
        }
        catch (OperationCanceledException e)
        {
            ShowError(e);
        }
        catch (Exception e)
        {
            AddActivity($"Ping failed: {e.Message}");
            ShowError(e);
            // the cartridge may be out of step now: connect again to start cleanly
            SetDisconnected("Not connected (connect again)");
        }
        finally
        {
            _busy = false;
            UpdateUi();
        }
    }

    private async Task DumpRomAsync()
    {
        if (_client is null || _busy) return;
        using var dlg = new SaveFileDialog
        {
            Title = "Save Xplorer 64 ROM",
            Filter = "ROM image (*.bin)|*.bin|All files (*.*)|*.*",
            FileName = $"xplorer64-{DateTime.Now:yyyyMMdd-HHmm}.bin",
            InitialDirectory = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string file = dlg.FileName;
        Settings.LastFolder = Path.GetDirectoryName(file);

        var client = _client;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        _progress.Maximum = Xplorer64Client.RomSize;
        _progress.Value = 0;
        SetStatus("Reading the ROM...");
        var sw = Stopwatch.StartNew();
        var progress = new Progress<int>(done =>
        {
            _progress.Value = done;
            SetStatusQuiet($"Reading the ROM... {done / 1024} of {Xplorer64Client.RomSize / 1024} KB");
        });
        try
        {
            var rom = await Task.Run(() => client.DumpRom(progress, ct), ct);
            await File.WriteAllBytesAsync(file, rom, CancellationToken.None);
            string sha1 = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(rom));
            AddActivity($"ROM read: {rom.Length / 1024} KB in {sw.Elapsed.TotalSeconds:F0} s -> {Path.GetFileName(file)} (SHA-1 {sha1[..12]}...)");
            SetStatus($"ROM saved to {file}");
        }
        catch (OperationCanceledException e)
        {
            AddActivity("ROM read cancelled (back in the menu)");
            ShowError(e);
        }
        catch (Exception e)
        {
            AddActivity($"ROM read failed: {e.Message}");
            ShowError(e);
            SetDisconnected("Not connected (reset the N64, then connect again)");
        }
        finally
        {
            _busy = false;
            UpdateUi();
        }
    }

    private async Task DumpGameAsync()
    {
        if (_client is null || _busy) return;
        var client = _client;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        _progress.Value = 0;
        SetStatus("Looking at the game cartridge...");
        try
        {
            // the header first, to name the file; the reader keeps running meanwhile
            var header = await Task.Run(() => client.ReadGameHeader(ct), ct);
            if (header is null)
            {
                AddActivity("No game cartridge found behind the Xplorer 64");
                SetStatus("No game cartridge found");
                MessageBox.Show(this, "No game cartridge was found behind the Xplorer 64.\n\n" +
                                      "Switch the N64 off, plug a game into the back of the Xplorer 64, switch it on again and connect.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string title = Xplorer64Client.GameTitle(header);
            string code = Xplorer64Client.GameCode(header);
            AddActivity($"Game cartridge: \"{title}\" ({code}, rev {header[0x3F]:X2})");

            string safe = string.Concat((title.Length > 0 ? title : "game").Split(Path.GetInvalidFileNameChars())).Replace(' ', '_');
            using var dlg = new SaveFileDialog
            {
                Title = $"Save game ROM: {title}",
                Filter = "N64 ROM, big-endian (*.z64)|*.z64|All files (*.*)|*.*",
                FileName = $"{safe}-{code}.z64",
                InitialDirectory = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(this) != DialogResult.OK)
            {
                SetStatus("Game dump not started");
                return;   // the reader is stopped in finally
            }
            string file = dlg.FileName;
            Settings.LastFolder = Path.GetDirectoryName(file);

            int size = 0;
            var sw = new Stopwatch();
            var progress = new Progress<int>(done =>
            {
                if (size == 0) return;
                _progress.Value = Math.Min(done, _progress.Maximum);
                double rate = done / sw.Elapsed.TotalSeconds;
                string left = rate > 0 ? $", about {TimeSpan.FromSeconds((size - done) / rate):m\\:ss} left" : "";
                SetStatusQuiet($"Reading the game... {done >> 10} of {size >> 10} KB ({rate / 1024:F1} KB/s{left})");
            });
            SetStatus("Finding the ROM size...");
            var rom = await Task.Run(() => client.DumpGame(s =>
            {
                size = s;
                sw.Start();
                BeginInvoke(() =>
                {
                    _progress.Maximum = s;
                    AddActivity($"Game ROM size: {s >> 20} MB");
                });
            }, progress, ct), ct);

            await File.WriteAllBytesAsync(file, rom, CancellationToken.None);
            string? cic = N64Checksum.Verify(rom);
            string sha1 = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(rom));
            AddActivity($"Game read: {rom.Length >> 20} MB in {sw.Elapsed:m\\:ss} -> {Path.GetFileName(file)} (SHA-1 {sha1[..12]}...)");
            if (cic is not null)
            {
                AddActivity($"Header checksum matches (CIC {cic}): dump OK");
                SetStatus($"Game saved to {file}");
            }
            else
            {
                AddActivity("Header checksum does NOT match: bad dump, or a game with an unusual CIC");
                SetStatus("Game saved, but the checksum does not match");
                MessageBox.Show(this, "The game was saved, but its header checksum does not match the data.\n\n" +
                                      "Either the dump is bad (dump it again and compare) or the game uses an unusual CIC.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (OperationCanceledException e)
        {
            AddActivity("Game dump cancelled (back in the menu)");
            ShowError(e);
        }
        catch (Exception e)
        {
            AddActivity($"Game dump failed: {e.Message}");
            ShowError(e);
            SetDisconnected("Not connected (reset the N64, then connect again)");
        }
        finally
        {
            // back to the menu if the reader still runs (dialog cancelled, cancel during the header);
            // a no-op otherwise, and after a failure the client is already closed
            if (_client == client)
                try { await Task.Run(() => client.StopReader(), CancellationToken.None); } catch (Exception) { }
            _busy = false;
            UpdateUi();
        }
    }

    private async Task ShowCodeListAsync()
    {
        if (_busy) return;
        if (_client is not { StableLink: true } client)
        {
            // not connected: from a file
            var f = new CodeListForm(FlashFromListAsync);
            f.Show(this);
            f.OpenFile();
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        _progress.Maximum = Xplorer64Client.RomSize;
        _progress.Value = 0;
        SetStatus("Reading the code list from the cartridge...");
        var progress = new Progress<int>(done =>
        {
            _progress.Value = done;
            SetStatusQuiet($"Reading the code list from the cartridge... {done / 1024} of {Xplorer64Client.RomSize / 1024} KB");
        });
        try
        {
            var rom = await Task.Run(() => client.DumpRom(progress, ct), ct);
            var list = CodeList.FromRom(rom);
            AddActivity($"Code list read: {list.Games.Count} games, {list.Games.Sum(g => g.Cheats.Count(c => !c.IsHeading))} cheats");
            SetStatus("Code list read");
            var f = new CodeListForm(FlashFromListAsync);
            f.Show(this);
            f.ShowRom(rom, $"Read from the cartridge on {client.PortName}, {DateTime.Now:yyyy-MM-dd HH:mm}");
        }
        catch (OperationCanceledException e)
        {
            AddActivity("Reading the code list cancelled (back in the menu)");
            ShowError(e);
        }
        catch (Exception e)
        {
            AddActivity($"Reading the code list failed: {e.Message}");
            ShowError(e);
            if (e is not FormatException) SetDisconnected("Not connected (reset the N64, then connect again)");
        }
        finally
        {
            _busy = false;
            UpdateUi();
        }
    }

    /// <summary>
    /// Flashes an image from the code list window ('U'): reads the cartridge's ROM first, refuses
    /// an image that differs outside the code list area, asks for confirmation, flashes, and after
    /// RESET reads the ROM back to compare. True if the cartridge now holds the image.
    /// </summary>
    private async Task<bool> FlashFromListAsync(IWin32Window owner, byte[] image)
    {
        if (_busy)
        {
            MessageBox.Show(owner, "Another action is running: wait until it is done.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        if (_client is not { StableLink: true } client)
        {
            MessageBox.Show(owner, "Connect to the Xplorer 64 first (main window, adapter firmware LPTUSB9 or later), with the N64 in the Xplorer menu.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        var progress = new Progress<int>(done =>
        {
            _progress.Value = done;
            SetStatusQuiet($"Reading the ROM to compare... {done / 1024} of {Xplorer64Client.RomSize / 1024} KB");
        });
        try
        {
            // 1. compare with what is on the cartridge now
            _progress.Maximum = Xplorer64Client.RomSize;
            _progress.Value = 0;
            SetStatus("Reading the ROM to compare...");
            var rom = await Task.Run(() => client.DumpRom(progress, ct), ct);
            var diff = Xplorer64Client.CompareRom(rom, image);
            if (diff.Bytes == 0)
            {
                SetStatus("The cartridge already holds this list");
                MessageBox.Show(owner, "The cartridge already holds exactly this image: nothing to flash.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
            if (diff.BytesOutsideList > 0)
            {
                AddActivity($"Flash refused: the image differs from the cartridge in {diff.BytesOutsideList} bytes outside the code list");
                SetStatus("Flash refused");
                MessageBox.Show(owner, $"The image differs from the cartridge's ROM in {diff.BytesOutsideList} bytes outside the code list area " +
                    $"(first difference at {diff.FirstOffset:X5}h): firmware or settings.\n\nNothing was flashed. Read the list from this " +
                    "cartridge again (Code list button while connected) and make the changes on that.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            // 2. confirmation
            if (MessageBox.Show(owner,
                    $"Flash the code list to the cartridge?\n\n{diff.Bytes:N0} bytes differ, in {diff.Pages256} block(s) of 256 bytes, all in the code list area; " +
                    "only those blocks are rewritten and the cartridge checks the whole flash afterwards.\n\n" +
                    "It takes about 25 seconds. Do not switch off the N64 or unplug the adapter meanwhile.",
                    Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            {
                SetStatus("Flash cancelled; nothing was written");
                return false;
            }

            // 3. flash (no cancel from here)
            _cancelButton.Enabled = false;
            _progress.Value = 0;
            AddActivity($"Flashing: {diff.Bytes} bytes in {diff.Pages256} block(s), first at {diff.FirstOffset:X5}h");
            var sw = Stopwatch.StartNew();
            bool ok = await Task.Run(() => client.FlashImage(image, msg => BeginInvoke(() => SetStatusQuiet(msg))), CancellationToken.None);
            if (!ok)
            {
                AddActivity("FLASH FAILED (\"FF\"): the cartridge shows \"Flash Failure!!! Comms available\"");
                SetStatus("Flash failed: leave the N64 on and flash again");
                MessageBox.Show(owner, "The cartridge reports that the flash does not match the image (\"Flash Failure!!! Comms available\").\n\n" +
                    "Leave the N64 ON and click Flash to cartridge again: the cartridge still takes the image.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            AddActivity($"Flashed and checked by the cartridge (\"OF\") in {sw.Elapsed.TotalSeconds:F0} s");
            SetStatus("Flashed: press RESET on the N64");

            // 4. after RESET: read back
            if (MessageBox.Show(owner, "Flashed: the cartridge checked the flash and shows \"Flash Completed\".\n\n" +
                    "Press RESET on the N64, wait for the Xplorer menu, then click OK to read the ROM back and compare. " +
                    "(Cancel skips the check.)", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return true;
            _cancelButton.Enabled = true;
            _progress.Value = 0;
            SetStatus("Reading the ROM back...");
            byte answer = await Task.Run(() => client.Ping(ct), ct);
            if (answer != Xplorer64Client.PingAnswer)
                throw new XplorerException($"Ping answered {answer:X2}h after RESET: is the Xplorer menu showing?");
            var back = await Task.Run(() => client.DumpRom(progress, ct), ct);
            var check = Xplorer64Client.CompareRom(back, image);
            if (check.Bytes == 0)
            {
                AddActivity("Read back after RESET: identical to the flashed image");
                SetStatus("Flashed and verified");
                MessageBox.Show(owner, "The cartridge's ROM is identical to the image: the new code list is on the cartridge.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                AddActivity($"Read back after RESET: {check.Bytes} bytes differ (first at {check.FirstOffset:X5}h)");
                SetStatus("Read back differs");
                MessageBox.Show(owner, $"After RESET {check.Bytes} bytes differ from the image (first at {check.FirstOffset:X5}h). " +
                    "Read it again; if it still differs, flash again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return true;
        }
        catch (OperationCanceledException e)
        {
            AddActivity("Cancelled (back in the menu)");
            ShowError(e);
            return false;
        }
        catch (Exception e)
        {
            AddActivity($"Flash: {e.Message}");
            ShowError(e);
            SetDisconnected("Not connected (reset the N64, then connect again)");
            return false;
        }
        finally
        {
            _busy = false;
            UpdateUi();
        }
    }

    public FireProgress Progress => _progress;

    public void Status(string text, bool log)
    {
        if (log) AddActivity(text);
        _status.Text = text;
    }

    /// <summary>For the live search: one action at a time on the connected client.</summary>
    public async Task<T?> RunAsync<T>(IWin32Window owner, string activity, Func<Xplorer64Client, CancellationToken, T> work) where T : class
    {
        if (_busy)
        {
            MessageBox.Show(owner, "Another action is running: wait until it is done.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }
        if (_client is not { StableLink: true } client)
        {
            MessageBox.Show(owner, "Connect first (main window, adapter firmware LPTUSB9 or later).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _busy = true;
        UpdateUi();
        SetStatus($"{activity}...");
        var sw = Stopwatch.StartNew();
        try
        {
            var r = await Task.Run(() => work(client, ct), ct);
            AddActivity($"{activity}: done in {sw.Elapsed.TotalSeconds:F1} s");
            _status.Text = "Ready";
            return r;
        }
        catch (OperationCanceledException)
        {
            AddActivity($"{activity}: cancelled");
            SetStatus("Cancelled");
            return null;
        }
        catch (Exception e)
        {
            AddActivity($"{activity} failed: {e.Message}");
            AppLog.Write($"ERROR {e.GetType().Name}: {e.Message}");
            SetStatus(e.Message);
            MessageBox.Show(owner, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }
        finally
        {
            _busy = false;
            UpdateUi();
        }
    }

    /// <summary>Status line without a log entry (for progress updates).</summary>
    private void SetStatusQuiet(string text) => _status.Text = text;

    private static string Message(Exception e) => e is OperationCanceledException ? "Cancelled." : e.Message;

    private void ShowError(Exception e)
    {
        var msg = Message(e);
        if (e is not OperationCanceledException) AppLog.Write($"ERROR {e.GetType().Name}: {e.Message}");
        SetStatus(msg);
        if (e is not OperationCanceledException)
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cts?.Cancel();
        _client?.Dispose();
        base.OnFormClosed(e);
    }
}
