using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;
using AutomationElement = FlaUI.Core.AutomationElements.AutomationElement;

namespace QQMemberExporter;

public sealed record AutoOptions(string Folder, int? Count, string StartQq, string? LogPath);

public sealed class MainForm : Form
{

    private readonly Button exportButton = new() { Text = "开始提取", Width = 130, Height = 38 };
    private readonly Button stopButton = new() { Text = "停止", Width = 90, Height = 38, Enabled = false };
    private readonly Button folderButton = new() { Text = "更改…", Width = 80, Height = 30 };
    private readonly Button openButton = new() { Text = "打开", Width = 64, Height = 30 };
    private readonly NumericUpDown countInput = new() { Minimum = 1, Maximum = 100000, Value = 5, Width = 95 };
    private readonly TextBox startInput = new() { Width = 155, PlaceholderText = "可选，起始 QQ 号" };
    private readonly CheckBox readAllInput = new() { Text = "从当前位置一直读到群成员末尾", AutoSize = true };
    private readonly TextBox folderBox = new() { ReadOnly = true, Width = 455, Height = 26 };
    private readonly TextBox log = new() { Multiline = true, ReadOnly = true, TabStop = false, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly Label status = new() { Text = "请先在电脑 QQ 打开目标群，并展开右侧群成员列表。", AutoSize = true };
    private readonly FolderBrowserDialog folderDialog = new() { Description = "选择 CSV 保存文件夹" };
    private readonly AutoOptions? auto;

    private StreamWriter? logFile;
    private UIA3Automation? uia;
    private AutomationElement? qqWindow;
    private AutomationElement? memberList;
    private volatile bool stopRequested;
    private bool running;
    private string folder;
    private static double dpiScale = 1;

    public MainForm(AutoOptions? autoOptions = null)
    {
        SuspendLayout();
        auto = autoOptions;
        folder = auto?.Folder ?? LoadFolder();
        Text = "QQ 群成员导出  ·  仅限非商业用途";
        Width = 900;
        Height = 520;
        MinimumSize = new Size(840, 510);
        Font = new Font("Microsoft YaHei UI", 10);

        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        ForeColor = Color.FromArgb(26, 47, 67);
        var top = new Panel { Dock = DockStyle.Top, Height = 260 };
        status.ForeColor = Color.FromArgb(17, 80, 114);
        status.Text = "先在电脑 QQ 展开目标群的成员列表。请仅在已获授权的群内使用。";
        log.BackColor = Color.FromArgb(245, 248, 251);
        log.ForeColor = ForeColor;
        log.BorderStyle = BorderStyle.None;
        exportButton.FlatStyle = FlatStyle.Flat;
        exportButton.FlatAppearance.BorderSize = 0;
        exportButton.BackColor = Color.FromArgb(13, 98, 134);
        exportButton.ForeColor = Color.White;
        status.Location = new Point(16, 15);
        status.AutoSize = false;
        status.Size = new Size(790, 42);

        var folderRow = new FlowLayoutPanel { Location = new Point(12, 58), Width = 870, Height = 36 };
        folderRow.Controls.AddRange(new Control[]
        {
            new Label { Text = "保存到", AutoSize = true, Padding = new Padding(0, 6, 6, 0) },
            folderBox, folderButton, openButton
        });

        var settings = new FlowLayoutPanel { Location = new Point(12, 100), Width = 870, Height = 40 };
        settings.Controls.AddRange(new Control[]
        {
            new Label { Text = "起始 QQ 号", AutoSize = true, Padding = new Padding(0, 8, 6, 0) },
            startInput,
            new Label { Text = "提取人数", AutoSize = true, Padding = new Padding(18, 8, 6, 0) },
            countInput
        });

        var options = new FlowLayoutPanel { Location = new Point(12, 144), Width = 870, Height = 34 };
        options.Controls.Add(readAllInput);

        var buttons = new FlowLayoutPanel { Location = new Point(12, 184), Width = 790, Height = 60 };
        foreach (var button in new[] { exportButton, stopButton })
        {
            button.AutoSize = true;
            button.Padding = new Padding(10, 0, 10, 0);
        }
        buttons.Controls.AddRange(new Control[] { exportButton, stopButton });

        buttons.Controls.Add(new Label
        {
            Text = "读取时鼠标会自动移动。切换到其他应用可中止。",
            ForeColor = Color.FromArgb(79, 97, 112),
            AutoSize = true, Padding = new Padding(10, 14, 0, 0)
        });
        top.Controls.AddRange(new Control[] { status, folderRow, settings, options, buttons });
        var outputPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = log.BackColor };
        outputPanel.Controls.Add(log);
        Controls.Add(outputPanel);
        Controls.Add(top);

        folderBox.Text = folder;
        ResumeLayout(true);
        ActiveControl = countInput;
        exportButton.Click += (_, _) => Begin();
        folderButton.Click += (_, _) => ChooseFolder();
        openButton.Click += (_, _) => OpenFolder();
        readAllInput.CheckedChanged += (_, _) => UpdateControls();
        stopButton.Click += (_, _) =>
        {
            stopRequested = true;
            Write("正在停止，已读到的号码会保留。");
        };
        FormClosing += (_, e) =>
        {
            if (!running || e.CloseReason != CloseReason.UserClosing) return;
            stopRequested = true;
            e.Cancel = true;
            Write("正在停止，请等文件保存完成后再关闭。");
        };
        UpdateControls();
        log.Text = "从列表当前第一行完整可见的成员开始，每次新建 CSV。"
            + Environment.NewLine + "首次建议试读 5 人，核对群名、昵称和 QQ 号后再继续。" + Environment.NewLine;
        if (auto != null)
        {
            logFile = new StreamWriter(auto.LogPath!, false, new UTF8Encoding(true)) { AutoFlush = true };
            Shown += (_, _) =>
            {
                if (auto.Count is { } c) countInput.Value = Math.Min(c, countInput.Maximum);
                readAllInput.Checked = auto.Count == null;
                startInput.Text = auto.StartQq;
                Begin();
                if (auto != null && !running)
                {
                    Environment.ExitCode = 1;
                    Close();
                }
            };
        }
    }

    private static string LoadFolder()
    {
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "QQ群成员导出");
        try
        {
            var path = SettingsPath();
            if (File.Exists(path))
            {
                var saved = File.ReadAllText(path).Trim();
                if (saved.Length > 0 && Directory.Exists(saved)) return saved;
            }
        }
        catch { }
        return fallback;
    }

    private static string SettingsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QQMemberExporter", "last-folder.txt");

    private static void SaveFolder(string path)
    {
        try
        {
            var file = SettingsPath();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, path);
        }
        catch { }
    }

    private void ChooseFolder()
    {
        folderDialog.SelectedPath = Directory.Exists(folder) ? folder : "";
        if (folderDialog.ShowDialog(this) != DialogResult.OK) return;
        folder = folderDialog.SelectedPath;
        folderBox.Text = folder;
        SaveFolder(folder);
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Write("打不开文件夹：" + ex.Message); }
    }

    private void UpdateControls()
    {
        exportButton.Enabled = readAllInput.Enabled = !running;
        startInput.Enabled = countInput.Enabled = !running && !readAllInput.Checked;
        folderButton.Enabled = !running;
        stopButton.Enabled = running;
    }

    private static IntPtr PickQQWindow(out string detail)
    {
        detail = "";
        var candidates = WindowApi.FindQQWindows();
        if (candidates.Count > 1)
        {
            detail = "检测到多个 QQ 主窗口，请只保留目标账号的一个主窗口。";
            return IntPtr.Zero;
        }
        return candidates.Count > 0 ? candidates[0] : IntPtr.Zero;
    }

    private void Begin()
    {
        if (running) return;
        if (auto == null && MessageBox.Show(this,
            "请确认你已获授权，且仅用于非商业目的。\n\n程序会操作鼠标，读取群名、成员昵称和 QQ 号，并在所选目录明文保存。请只打开一个目标群，切勿切换群聊。继续吗？",
            "开始前确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Information,
            MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        var readAll = readAllInput.Checked;
        var start = readAll ? "" : startInput.Text.Trim();
        if (start.Length > 0 && !ExportFormat.QqNumberPattern.IsMatch(start))
        {
            Write("起始 QQ 号格式不正确。");
            return;
        }
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex)
        {
            Write("保存文件夹不可用：" + ex.Message);
            return;
        }
        if (auto == null) SaveFolder(folder);

        var qq = PickQQWindow(out var pickDetail);
        if (qq == IntPtr.Zero)
        {
            Write("没有可用的 QQ 窗口。请先登录电脑 QQ、打开目标群，再点开始提取。");
            if (pickDetail.Length > 0) Write("诊断：" + pickDetail);
            return;
        }

        WindowApi.GetWindowThreadProcessId(qq, out var processId);

        running = true;
        stopRequested = false;
        UpdateControls();
        var destination = GetNewPath(folder);
        int? limit = readAll ? null : (int)countInput.Value;
        var worker = new Thread(() => Run(destination, limit, start, (int)processId, qq))
        {
            IsBackground = true,
            Name = "QQ member export"
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private static string GetNewPath(string targetFolder)
    {
        var baseName = $"QQ群成员_{DateTime.Now:yyyyMMdd_HHmmss}";
        var path = Path.Combine(targetFolder, baseName + ".csv");
        for (var suffix = 2; File.Exists(path); suffix++)
            path = Path.Combine(targetFolder, $"{baseName}_{suffix}.csv");
        return path;
    }

    private bool Connect(IntPtr handle)
    {
        try { uia?.Dispose(); } catch { }
        uia = new UIA3Automation();
        qqWindow = uia.FromHandle(handle);
        memberList = qqWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Pane).And(cf.ByName("群成员列表")));
        return memberList != null;
    }

    private void Run(string destination, int? limit, string startQq, int processId, IntPtr handle)
    {
        var activeHandle = handle;
        var wasMaximized = WindowApi.IsZoomed(handle);
        try
        {
            WindowApi.BringToFront(activeHandle);
            Thread.Sleep(500);
            dpiScale = WindowApi.GetDpiScale(activeHandle);
            Connect(activeHandle);
            if (memberList == null)
                throw new InvalidOperationException("找不到右侧群成员列表。请在群聊里展开右侧成员栏后再试。");

            var listRect = memberList.BoundingRectangle;
            if (listRect.Width < 100 || listRect.Height < 100)
                throw new InvalidOperationException("群成员列表没有显示在屏幕上，请展开右侧成员栏。");
            var groupName = FindGroupName(qqWindow!, listRect);
            var unit = Math.Max(1, (int)Math.Round(dpiScale));

            var rowHeight = 32 * unit;
            {
                var probeRows = GetRows(memberList!);
                var tops = probeRows.Select(r => r.Bounds.Top).Distinct().OrderBy(v => v).ToList();
                var diffs = new List<int>();
                for (var i = 1; i < tops.Count; i++)
                {
                    var d = tops[i] - tops[i - 1];
                    if (d >= 12) diffs.Add(d);
                }
                if (diffs.Count > 0) rowHeight = Math.Max(12, diffs.Min());
            }
            var visibleCount = Math.Max(1, (int)Math.Round(listRect.Height / (double)rowHeight));
            var declared = ReadDeclaredCount(qqWindow!, listRect);
            Write("已连接到 QQ，从第一行完整可见的成员开始读取。");
            Write($"QQ 显示本群 {declared?.ToString() ?? "未知"} 人；一屏约 {visibleCount} 行。");

            var seen = new HashSet<string>();
            var unread = new List<string>();
            var foundStart = startQq.Length == 0;
            var target = limit ?? int.MaxValue;
            var failureLog = Path.ChangeExtension(destination, ".未读.txt");
            using var output = new StreamWriter(
                new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
                new UTF8Encoding(true));
            output.WriteLine(ExportFormat.Header);
            output.Flush();

            try
            {
                var reconnects = 0;
                var bottomHits = 0;
                var readCount = 0;
                // 系统会把一格滚轮解释为多行，因此一次只发一格。
                const int step = 1;
                var done = new HashSet<string>();

                while (!stopRequested && seen.Count < target)
                {
                    try
                    {
                        if (!WindowApi.QQHasFocus(activeHandle))
                        {
                            Write("已切换到其他应用，停止读取。");
                            stopRequested = true;
                            break;
                        }
                        var currentListRect = memberList!.BoundingRectangle;
                        if (currentListRect.Width < 100 || currentListRect.Height < 100)
                            throw new InvalidOperationException("群成员列表不见了");

                        var view = GetFullyVisibleRows(memberList!, currentListRect);
                        if (view.Length == 0)
                        {
                            if (!WheelDown(activeHandle, currentListRect, step)) { if (++bottomHits >= 3) break; }
                            continue;
                        }

                        // 只保留当前画面里还在的“已点过”记录，这样同名成员滚回来时能重新点
                        done.RemoveWhere(n => !view.Any(r => r.Name == n));

                        // 选当前画面里第一个还没点过的行
                        VisibleRow? targetRow = null;
                        foreach (var r in view)
                            if (!done.Contains(r.Name)) { targetRow = r; break; }

                        if (targetRow == null)
                        {
                            // 连续三次无法滚动就停止，避免在同一位置反复操作。
                            if (!WheelDown(activeHandle, currentListRect, step))
                            {
                                if (++bottomHits >= 3) break;
                            }
                            else { bottomHits = 0; }
                            continue;
                        }

                        var hit = targetRow;
                        var card = ReadMember(activeHandle, processId, currentListRect, hit);
                        if (stopRequested) break;
                        readCount++;
                        done.Add(hit.Name);

                        if (card == null)
                        {
                            unread.Add(hit.Name);
                            continue;
                        }
                        bottomHits = 0;

                        if (!foundStart)
                        {
                            if (card.Number != startQq) continue;
                            foundStart = true;
                            Write("已找到指定起始成员，从这里开始保存。");
                        }
                        if (!seen.Add(card.Number!)) continue;
                        var nickname = PickNickname(hit.Name, card.Nickname);
                        output.WriteLine(ExportFormat.Row(groupName, nickname, card.Number!));
                        output.Flush();
                        if (seen.Count <= 3 || seen.Count % 20 == 0)
                            Write($"已保存 {seen.Count} 个 QQ 号（已点开第 {readCount} 个成员）。");
                    }
                    catch (Exception ex) when (ex is not IOException and not UnauthorizedAccessException)
                    {
                        reconnects++;
                        Write($"辅助功能接口出错（{ex.Message}），正在重连…第 {reconnects} 次");
                        Thread.Sleep(400);
                        if (!Connect(activeHandle))
                        {
                            Thread.Sleep(700);
                            if (!Connect(activeHandle))
                                throw new InvalidOperationException("和 QQ 的辅助功能连接断了，请重新展开右侧成员列表后再试。");
                        }
                        if (reconnects >= 3) throw new InvalidOperationException("辅助功能接口反复出错，已停止。");
                    }
                }
            }
            finally
            {
                if (unread.Count > 0)
                    File.WriteAllLines(failureLog, unread, Encoding.UTF8);
            }

            var summary = stopRequested ? "已停止" : !foundStart ? "没找到指定起始成员" :
                seen.Count >= target ? "达到设定人数" : "已到末尾或列表无法继续滚动";
            var count = target == int.MaxValue ? $"{seen.Count}" : $"{seen.Count}/{target}";
            Write($"{summary}，共保存 {count} 个不同 QQ 号。");
            Write("CSV：" + destination);
            if (unread.Count > 0) Write($"有 {unread.Count} 个成员没读到，清单在：{failureLog}");
            Environment.ExitCode = stopRequested || !foundStart || seen.Count == 0 ? 2 : 0;
        }
        catch (Exception ex)
        {
            Write("未完成：" + ex.Message);
            Environment.ExitCode = 1;
        }
        finally
        {
            try { uia?.Dispose(); } catch { }
            uia = null;
            if (!wasMaximized && WindowApi.IsZoomed(handle)) WindowApi.ShowWindow(handle, 4);
            BeginInvoke(() =>
            {
                running = false;
                UpdateControls();
                if (auto != null)
                {
                    logFile?.Flush();
                    logFile?.Dispose();
                    logFile = null;
                    Close();
                }
            });
        }
    }

    private bool WheelDown(IntPtr activeWindow, Rectangle listRect, int steps)
    {
        var before = scrollPct();
        var cx = listRect.Left + listRect.Width / 2;
        var cy = listRect.Top + listRect.Height / 2;
        if (stopRequested || WindowApi.WindowAt(cx, cy) != activeWindow || !WindowApi.QQHasFocus(activeWindow))
        {
            stopRequested = true;
            return false;
        }
        WindowApi.SetCursorPos(cx, cy);
        Thread.Sleep(50);
        for (var i = 0; i < steps && !stopRequested; i++)
        {
            if (!WindowApi.QQHasFocus(activeWindow) || Cursor.Position != new Point(cx, cy)
                || WindowApi.WindowAt(cx, cy) != activeWindow) { stopRequested = true; return false; }
            WindowApi.Wheel(-120);
            Thread.Sleep(35);
        }
        Thread.Sleep(280);
        var after = scrollPct();
        return Math.Abs(after - before) > 0.0001 || Math.Abs(after - 100) < 0.01 && Math.Abs(before - 100) > 0.01;

        double scrollPct()
        {
            try { return memberList!.Patterns.Scroll.Pattern.VerticalScrollPercent.Value; }
            catch { return 0; }
        }
    }

    private CardInfo? ReadMember(IntPtr handle, int processId, Rectangle listRect, VisibleRow row)
    {
        if (stopRequested || !WindowApi.QQHasFocus(handle)) { stopRequested = true; return null; }
        if (WindowApi.GetForegroundWindow() != handle)
        {
            WindowApi.KeyEscape();
            Thread.Sleep(100);
        }
        var target = new Point(row.Bounds.Left + row.Bounds.Height * 5 / 8, row.Bounds.Top + row.Bounds.Height / 2);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (stopRequested || !WindowApi.ClickMember(handle, target))
            {
                stopRequested = true;
                return null;
            }
            var deadline = Environment.TickCount64 + 1400;
            while (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(110);
                if (stopRequested || !WindowApi.QQHasFocus(handle)) { stopRequested = true; return null; }
                var cardHandle = WindowApi.FindCardWindow(processId, listRect, row.Bounds);
                if (cardHandle == IntPtr.Zero) continue;
                var info = ParseCard(uia!, cardHandle);
                if (info?.Number == null) continue;
                if (!NicknameMatches(row.Name, info.Nickname))
                {
                    Thread.Sleep(160);
                    info = ParseCard(uia!, cardHandle);
                    if (info?.Number == null || !NicknameMatches(row.Name, info.Nickname)) continue;
                }
                if (WindowApi.QQHasFocus(handle)) WindowApi.KeyEscape();
                Thread.Sleep(110);
                return info;
            }
            if (!WindowApi.QQHasFocus(handle)) { stopRequested = true; return null; }
            WindowApi.KeyEscape();
            Thread.Sleep(140);
        }
        return null;
    }

    private static CardInfo? ParseCard(UIA3Automation automation, IntPtr cardHandle)
    {
        AutomationElement popup;
        try { popup = automation.FromHandle(cardHandle); }
        catch { return null; }
        var texts = popup.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
            .Select(e => (Name: (e.Name ?? "").Trim(), Rect: e.BoundingRectangle))
            .Where(x => x.Name.Length > 0)
            .ToList();
        return ParseCardText(texts);
    }

    internal static CardInfo? ParseCardText(List<(string Name, Rectangle Rect)> texts)
    {
        if (texts.Count == 0) return null;

        var tolerance = Math.Max(6, (int)Math.Round(10 * dpiScale));
        string? number = null;
        var qqLabel = texts.FirstOrDefault(x => Regex.IsMatch(x.Name, @"^QQ\s*(号)?\s*[:：]?$"));
        if (qqLabel.Name != null)
        {
            var candidate = texts
                .Where(x => ExportFormat.QqNumberPattern.IsMatch(x.Name) &&
                            Math.Abs(x.Rect.Top - qqLabel.Rect.Top) <= tolerance &&
                            x.Rect.Left > qqLabel.Rect.Left)
                .OrderBy(x => Math.Abs(x.Rect.Left - qqLabel.Rect.Left))
                .FirstOrDefault();
            if (candidate.Name != null) number = candidate.Name;
        }
        if (number == null)
        {
            foreach (var text in texts)
            {
                var inline = Regex.Match(text.Name, @"^QQ\s*(?:号)?\s*[:：]\s*([1-9][0-9]{4,11})$");
                if (inline.Success) { number = inline.Groups[1].Value; break; }
            }
        }
        string? Field(string label)
        {
            var found = texts.FirstOrDefault(x => x.Name == label);
            if (found.Name == null) return null;
            var parts = texts
                .Where(x => x.Rect.Left > found.Rect.Left && Math.Abs(x.Rect.Top - found.Rect.Top) <= tolerance)
                .OrderBy(x => x.Rect.Left)
                .Select(x => x.Name)
                .ToList();
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }

        return new CardInfo(number, Field("群昵称") ?? Field("昵称") ?? Field("备注"), Field("备注"));
    }

    private static bool NicknameMatches(string rowName, string? cardNickname)
    {
        if (string.IsNullOrWhiteSpace(cardNickname)) return true;
        var a = Squash(rowName);
        var b = Squash(cardNickname!);
        if (a.Length == 0 || b.Length == 0) return true;
        return a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal);
    }

    private static string Squash(string value) =>
        new(value.Where(c => !char.IsWhiteSpace(c) && c != '…' && c != '.').ToArray());

    private static string PickNickname(string rowName, string? cardNickname)
    {
        if (string.IsNullOrWhiteSpace(cardNickname)) return rowName;
        var card = cardNickname!.Trim();
        var row = rowName.Trim();
        if (row.EndsWith('…') || row.EndsWith("...", StringComparison.Ordinal)) return card;
        return card.Length >= row.Length ? card : row;
    }

    private VisibleRow[] GetRows(AutomationElement list)
    {
        var rows = new List<VisibleRow>();
        var children = list.FindAllChildren();
        foreach (var child in children)
        {
            if (child.ControlType != ControlType.Group) continue;
            var bounds = child.BoundingRectangle;
            if (bounds.Width < 40 || bounds.Height < 15) continue;
            var name = child.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;
            rows.Add(new VisibleRow(name!, bounds, child));
        }
        return rows.OrderBy(row => row.Bounds.Top).ToArray();
    }

    private VisibleRow[] GetFullyVisibleRows(AutomationElement list, Rectangle listRect)
    {
        var rows = new List<VisibleRow>();
        foreach (var child in list.FindAllChildren())
        {
            if (child.ControlType != ControlType.Group) continue;
            var bounds = child.BoundingRectangle;
            if (bounds.Width < 40 || bounds.Height < 15) continue;
            if (bounds.Top < listRect.Top || bounds.Bottom > listRect.Bottom) continue;
            var name = child.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;
            rows.Add(new VisibleRow(name!, bounds, child));
        }
        return rows.OrderBy(row => row.Bounds.Top).ToArray();
    }

    private static int? ReadDeclaredCount(AutomationElement window, Rectangle listRect)
    {
        try
        {
            var texts = window.FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
                .Select(e => (Name: (e.Name ?? "").Trim(), Rect: e.BoundingRectangle))
                .Where(x => x.Name.StartsWith("群聊成员", StringComparison.Ordinal))
                .ToList();
            foreach (var t in texts)
            {
                var digits = new string(t.Name.Where(char.IsDigit).ToArray());
                if (int.TryParse(digits, out var value) && value > 0) return value;
            }
        }
        catch { }
        return null;
    }

    private static string FindGroupName(AutomationElement window, Rectangle listRect)
    {
        var buttons = window.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            .Where(b => !string.IsNullOrWhiteSpace(b.Name))
            .Select(b => (Name: b.Name!.Trim(), Rect: b.BoundingRectangle))
            .ToList();
        var unit = Math.Max(1, (int)Math.Round(dpiScale));

        var messageList = window.FindFirstDescendant(cf => cf.ByControlType(ControlType.Pane).And(cf.ByName("消息列表")));
        if (messageList != null)
        {
            var anchor = messageList.BoundingRectangle;
            var title = buttons
                .Where(b => b.Rect.Left >= anchor.Left - 10 * unit && b.Rect.Left <= anchor.Left + 80 * unit &&
                            Math.Abs(b.Rect.Top - (anchor.Top - 35 * unit)) <= 35 * unit &&
                            b.Rect.Width >= 30 && b.Rect.Width <= 400 * unit &&
                            b.Rect.Width > b.Rect.Height)
                .OrderByDescending(b => b.Name.Length)
                .FirstOrDefault();
            if (title.Name != null) return title.Name;
        }

        var fallback = buttons
            .Where(b => b.Rect.Right < listRect.Left && b.Rect.Left > listRect.Left - 900 * unit &&
                        b.Rect.Top < listRect.Top - 150 * unit && b.Rect.Top > listRect.Top - 420 * unit &&
                        b.Rect.Width >= 40 && b.Rect.Width <= 400 * unit)
            .OrderByDescending(b => b.Name.Length)
            .FirstOrDefault();
        return fallback.Name ?? "当前群";
    }

    private void Write(string message)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Write(message)); return; }
        var line = $"{DateTime.Now:HH:mm:ss} {message}";
        log.AppendText(line + Environment.NewLine);
        status.Text = message.Length > 70 ? message[..70] + "…" : message;
        logFile?.WriteLine(line);
    }
}

internal sealed record VisibleRow(string Name, Rectangle Bounds, AutomationElement Element);

internal sealed record CardInfo(string? Number, string? Nickname, string? Remark);

internal static class WindowApi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private delegate bool EnumProc(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr handle, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr handle);

    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr handle);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);

    public static IntPtr WindowAt(int x, int y) => GetAncestor(WindowFromPoint(new Point(x, y)), 2);

    public static bool QQHasFocus(IntPtr handle)
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        if (front == handle) return true;
        var title = new StringBuilder(256);
        GetWindowTextW(front, title, 256);
        if (!title.ToString().Contains("资料卡")) return false;
        GetWindowThreadProcessId(front, out var pid);
        return Process.GetProcessesByName("QQ").Any(p => p.Id == pid);
    }

    public static bool ClickMember(IntPtr handle, Point target)
    {
        if (!QQHasFocus(handle) || WindowAt(target.X, target.Y) != handle) return false;
        if (!SetCursorPos(target.X, target.Y)) return false;
        Thread.Sleep(35);
        if (GetForegroundWindow() != handle || Cursor.Position != target ||
            WindowAt(target.X, target.Y) != handle) return false;
        mouse_event(2u, 0, 0, 0, IntPtr.Zero);
        Thread.Sleep(35);
        mouse_event(4u, 0, 0, 0, IntPtr.Zero);
        return true;
    }

    public static void KeyEscape()
    {
        keybd_event(27, 0, 0, IntPtr.Zero);
        keybd_event(27, 0, 2, IntPtr.Zero);
        Thread.Sleep(50);
    }

    public static void Wheel(int delta) => mouse_event(0x0800, 0, 0, delta, IntPtr.Zero);

    public static double GetDpiScale(IntPtr handle)
    {
        try
        {
            var dpi = GetDpiForWindow(handle);
            return dpi >= 96 ? dpi / 96.0 : 1.0;
        }
        catch { return 1.0; }
    }

    public static void BringToFront(IntPtr handle)
    {
        ShowWindow(handle, 5);
        ShowWindow(handle, 3);
        SetForegroundWindow(handle);
        Thread.Sleep(160);
    }

    public static List<IntPtr> FindQQWindows()
    {
        var qqPids = Process.GetProcessesByName("QQ").Select(p => (uint)p.Id).ToHashSet();
        var found = new List<(IntPtr Handle, long Area)>();
        EnumWindows((handle, _) =>
        {
            var title = new StringBuilder(256);
            GetWindowTextW(handle, title, 256);
            if (title.ToString() != "QQ") return true;
            var cls = new StringBuilder(256);
            GetClassNameW(handle, cls, 256);
            if (!cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;
            if (!GetWindowRect(handle, out var r)) return true;
            GetWindowThreadProcessId(handle, out var pid);
            var area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
            if (qqPids.Contains(pid) && IsWindowVisible(handle)) found.Add((handle, area));
            return true;
        }, IntPtr.Zero);
        return found.OrderByDescending(x => x.Area).Select(x => x.Handle).ToList();
    }

    public static IntPtr FindCardWindow(int processId, Rectangle listRect, Rectangle row)
    {
        var pids = Process.GetProcessesByName("QQ").Select(p => (uint)p.Id).ToHashSet();
        pids.Add((uint)processId);
        var best = IntPtr.Zero;
        var bestScore = int.MaxValue;
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (!pids.Contains(pid)) return true;
            if (!IsWindowVisible(handle)) return true;
            var title = new StringBuilder(256);
            GetWindowTextW(handle, title, 256);
            if (!title.ToString().Contains("资料卡")) return true;
            if (!GetWindowRect(handle, out var r)) return true;
            var width = r.Right - r.Left;
            var height = r.Bottom - r.Top;
            if (width < 160 || height < 160) return true;
            if (r.Bottom < row.Top || r.Top > row.Bottom) return true;
            if (r.Left > listRect.Left) return true;
            var score = Math.Abs(r.Top - row.Top) + Math.Abs(r.Right - listRect.Left);
            if (score >= bestScore) return true;
            bestScore = score;
            best = handle;
            return true;
        }, IntPtr.Zero);
        return best;
    }
}
