using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XmrthGenerator;

internal sealed class Dashboard : Form
{
    readonly DataGridView table = new DataGridView();
    readonly Button refresh = new Button(), run = new Button(), copy = new Button(), save = new Button();
    readonly NumericUpDown count = new NumericUpDown();
    readonly Label status = new Label(), note = new Label();
    readonly ProgressBar progress = new ProgressBar();
    static readonly Color ink = Color.FromArgb(24, 49, 73), blue = Color.FromArgb(19, 94, 166);
    Discovery scan;
    CancellationTokenSource cancellation;
    readonly Func<Discovery> read;

    public Dashboard() : this(Discovery.Read) { }
    internal Dashboard(Func<Discovery> source)
    {
        read = source;
        Text = "XmrthGenerator    /    远程连接与分流";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1100, 580);
        MinimumSize = new Size(960, 550);
        BackColor = Color.FromArgb(243, 247, 251);
        ForeColor = ink;
        Font = new Font("Microsoft YaHei UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 14, 22, 14), ColumnCount = 1, RowCount = 9 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 46, 32, 56, 0, 10, 38, 32, 50, 48 })
            layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        Controls.Add(layout);
        Label LabelAt(string text, int row, float size, bool bold = false, Label control = null)
        {
            var l = control ?? new Label();
            l.Text = text; l.Dock = DockStyle.Fill; l.TextAlign = ContentAlignment.MiddleLeft;
            l.AutoEllipsis = true; l.Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular);
            layout.Controls.Add(l, 0, row);
            return l;
        }
        LabelAt("Tailscale 远程连接", 0, 17, true);
        LabelAt("正在检测…", 1, 10, false, status).ForeColor = blue;
        FlowLayoutPanel Bar(int row)
        {
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            layout.Controls.Add(bar, 0, row); return bar;
        }
        void ButtonAt(FlowLayoutPanel bar, Button b, string title, bool primary = false)
        {
            b.Size = new Size(132, 38); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
            b.BackColor = primary ? blue : Color.FromArgb(221, 232, 243); b.ForeColor = primary ? Color.White : ink;
            b.Text = title; b.Margin = new Padding(3, 5, 10, 3); bar.Controls.Add(b);
        }
        var top = Bar(2);
        ButtonAt(top, refresh, "重新检测");
        top.Controls.Add(new Label { Text = "每台采样次数", AutoSize = true, Margin = new Padding(15, 14, 8, 3) });
        count.Minimum = 1; count.Maximum = 300; count.Value = 25; count.Width = 78; count.Margin = new Padding(2, 11, 14, 3);
        top.Controls.Add(count);
        ButtonAt(top, run, "测试延迟", true);
        top.Controls.Add(new Label { Text = "勾选设备后测试，时间单位为 ms", AutoSize = true, Margin = new Padding(10, 14, 2, 3) });
        layout.Controls.Add(table, 0, 3);
        ConfigureTable();
        progress.Dock = DockStyle.Fill; progress.Margin = new Padding(3, 2, 3, 2); layout.Controls.Add(progress, 0, 4);
        LabelAt("等待检测", 5, 10, true, note);
        LabelAt("按 Tailscale 地址测试 ICMP 往返延迟。平均值只统计成功响应，丢包率不含本机探测错误。", 6, 9);
        LabelAt("xmrth 扩展脚本", 7, 13, true);
        var bottom = Bar(8);
        ButtonAt(bottom, copy, "复制脚本");
        ButtonAt(bottom, save, "保存脚本", true);
        bottom.Controls.Add(new Label { Text = "勾选的公网对端将绕过 TUN，影响访问该地址的所有程序。", AutoSize = true, Margin = new Padding(8, 13, 0, 2) });
        refresh.Click += async (s, e) => await Detect();
        run.Click += async (s, e) => await Measure();
        copy.Click += (s, e) => Output(false);
        save.Click += (s, e) => Output(true);
        FormClosing += (s, e) => cancellation?.Cancel();
        Busy(true);
        Shown += async (s, e) => await Detect();
    }

    void ConfigureTable()
    {
        table.Dock = DockStyle.Fill;
        table.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        table.AllowUserToAddRows = table.AllowUserToDeleteRows = table.AllowUserToResizeRows = false;
        table.RowHeadersVisible = false; table.MultiSelect = false; table.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        table.BackgroundColor = Color.White; table.BorderStyle = BorderStyle.None;
        table.GridColor = Color.FromArgb(226, 233, 240);
        table.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        table.EnableHeadersVisualStyles = false;
        table.ColumnHeadersDefaultCellStyle.BackColor = ink;
        table.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        table.ColumnHeadersDefaultCellStyle.SelectionBackColor = ink;
        table.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 238, 255);
        table.DefaultCellStyle.SelectionForeColor = ink;
        table.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 251, 254);
        table.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        table.RowTemplate.Height = Font.Height * 2 + 10;
        table.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "选", FillWeight = 35, MinimumWidth = 34 });
        string[] headers = { "设备 / RDP", "Tailscale IP", "路径 / 排除项", "已测", "最近", "平均", "最低 – 最高", "丢包率", "错误" };
        int[] weights = { 170, 138, 195, 56, 86, 76, 122, 76, 55 };
        for (int i = 0; i < headers.Length; i++)
            table.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = headers[i],
                FillWeight = weights[i],
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True }
            });
        table.CurrentCellDirtyStateChanged += (s, e) => { if (table.IsCurrentCellDirty) table.CommitEdit(DataGridViewDataErrorContexts.Commit); };
    }

    void Busy(bool value)
    {
        refresh.Enabled = count.Enabled = !value;
        table.Columns[0].ReadOnly = value;
        run.Enabled = !value && table.Rows.Count > 0;
        copy.Enabled = save.Enabled = !value && scan?.Port > 0;
    }

    static void SetPeer(DataGridViewRow row, Peer p)
    {
        row.Tag = p;
        row.Cells[1].Value = p.HostName + (p.Rdp ? "\nRDP 已连接" : "");
        row.Cells[2].Value = p.IP;
        row.Cells[3].Value = p.PathText + (p.Route == null ? "" : p.Route == "" ? "\n内网已覆盖" : "\n" + p.Route);
    }

    async Task Detect()
    {
        Busy(true); table.Rows.Clear(); progress.Value = 0;
        note.Text = "读取 Tailscale 和远程桌面连接…";
        try
        {
            var result = await Task.Run(read);
            if (IsDisposed) return;
            scan = result;
            status.Text = scan.Status;
            foreach (var p in scan.Peers)
            {
                int i = table.Rows.Add(p.Rdp, "", "", "", 0, "—", "—", "—", "—", 0);
                SetPeer(table.Rows[i], p);
            }
            note.Text = $"检测到 {scan.Peers.Count} 台设备   ·   默认勾选 {scan.Peers.Count(p => p.Rdp)} 台远程桌面对端（TCP 3389）";
        }
        catch (Exception e) { scan = null; status.Text = "检测失败"; note.Text = e.Message; }
        finally { if (!IsDisposed) Busy(false); }
    }

    internal IEnumerable<DataGridViewRow> SelectedRows() => table.Rows.Cast<DataGridViewRow>().Where(r => true.Equals(r.Cells[0].Value));
    internal async Task Measure()
    {
        if (cancellation != null) { cancellation.Cancel(); run.Enabled = false; note.Text = "正在停止…"; return; }
        var rows = SelectedRows().ToArray();
        if (rows.Length == 0) { note.Text = "请先勾选至少一台设备。"; return; }
        int n = (int)count.Value;
        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        Busy(true); run.Text = "停止测试"; run.Enabled = true;
        progress.Value = 0; progress.Maximum = n * rows.Length;
        foreach (DataGridViewRow row in table.Rows) UpdateRow(row, new Samples());
        note.Text = "正在等待首个响应…";
        try
        {
            await Task.WhenAll(rows.Select(row => Samples.Measure(IPAddress.Parse(((Peer)row.Tag).IP), n, token, stats =>
            {
                if (IsDisposed) return;
                UpdateRow(row, stats);
                progress.Value++;
                note.Text = $"已完成 {progress.Value} / {progress.Maximum} 次探测";
            })));
            if (IsDisposed) return;
            run.Enabled = false;
            note.Text = "正在核对最新直连路径…";
            var updated = await Task.Run(read);
            if (IsDisposed) return;
            scan = updated; status.Text = scan.Status;
            foreach (DataGridViewRow row in table.Rows)
            {
                var old = (Peer)row.Tag;
                var now = updated.Peers.FirstOrDefault(p => p.IP == old.IP);
                if (now == null) { old.CurAddr = null; old.Rdp = false; old.Active = false; row.Cells[0].Value = false; }
                SetPeer(row, now ?? old);
            }
            note.Text = (token.IsCancellationRequested ? "已停止，保留已有结果" : "测试完成") + $"   ·   {DateTime.Now:HH:mm:ss}   ·   结果仅反映本次采样";
        }
        catch (Exception e) { scan = null; note.Text = "请重新检测。" + e.Message; }
        finally
        {
            cancellation.Dispose(); cancellation = null;
            if (!IsDisposed) { run.Text = "测试延迟"; Busy(false); }
        }
    }

    internal static void UpdateRow(DataGridViewRow row, Samples s)
    {
        object[] v = { s.Attempts, s.Last, s.Average, s.Range, s.Loss, s.Errors };
        for (int i = 0; i < v.Length; i++) row.Cells[i + 4].Value = v[i];
        var color = s.Lost > 0 || s.Errors > 0 ? Color.Firebrick : Color.FromArgb(0, 113, 94);
        row.Cells[8].Style.ForeColor = row.Cells[8].Style.SelectionForeColor = color;
    }

    void Output(bool file)
    {
        try
        {
            var peers = SelectedRows().Select(r => (Peer)r.Tag).ToList();
            if ((peers.Count == 0 || peers.Any(p => p.Route == null)) &&
               MessageBox.Show("未勾选设备或部分设备没有可用的直连地址。跳过这些地址并继续生成？", "排除项检查", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            var script = scan.Build(peers);
            if (file)
            {
                using var dialog = new SaveFileDialog { Filter = "脚本文本|*.txt", FileName = "xmrth-Desktop-AI.js.txt" };
                if (dialog.ShowDialog() != DialogResult.OK) return;
                File.WriteAllText(dialog.FileName, script, new UTF8Encoding(false));
            }
            else Clipboard.SetText(script);
            note.Text = (file ? "脚本已保存" : "脚本已复制") + "，请在 xmrth 订阅的专属扩展脚本中应用。";
        }
        catch (Exception e) { MessageBox.Show(e.Message); }
    }
}
