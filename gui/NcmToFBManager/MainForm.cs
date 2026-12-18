// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace NcmToFBManager
{
    internal sealed class MainForm : Form
    {
        private Panel pnlHome;
        private Panel pnlSettings;
        private Panel pnlDiag;
        private Panel pnlHelp;

        private SidebarNavButton navHome;
        private SidebarNavButton navSettings;
        private SidebarNavButton navDiag;
        private SidebarNavButton navHelp;
        private StatusBadge badgeSidebarBridge;
        private Label lblSidebarPorts;

        private StatusBadge badgeNcm;
        private StatusBadge badgeFoobar;
        private StatusBadge badgeBridge;
        private Label lblNcmMeta;
        private Label lblFoobarMeta;
        private Label lblBridgeMeta;

        private StatusBadge badgeSource;
        private StatusBadge badgeSplLevel;
        private Label lblDbfsBig;
        private Label lblDbfsSub;
        private Label lblSplBig;
        private Label lblSplSub;

        private TextBox txtNcm;
        private TextBox txtFoobar;
        private TextBox txtProfile;
        private TextBox txtBetter;
        private TextBox txtDiagInfo;
        private TextBox txtHelp;
        private CheckBox chkCloseNcm;
        private CheckBox chkCloseFoobar;
        private CheckBox chkLinkClosePlayers;
        private CheckBox chkAutoEnableOnStart;
        private CheckBox chkDisableBridgeOnExit;
        private CheckBox chkLockVolume;
        private ModernButton btnToggleBridge;
        private ModernButton btnInstall;
        private VolumeKnobControl volumeKnob;
        private AudioLevelBar levelBar;
        private ModernButton btnMuteToggle;
        private Label lblVolSummary;
        private NumericUpDown numRefSpl;
        private Timer uiTimer;
        private Timer meterTimer;
        private bool busy;
        private bool closingApplied;
        private bool suppressLinkClose;
        private bool lastFoobarRunning;
        private bool lastNcmRunning;
        private bool lastBridgeListening;
        private bool lastControlConnected;
        private int consecutiveControlFailures;
        private bool masterMuted;
        private bool meterPollBusy;
        private float lastSyncedFbDb = -999.0f;
        private readonly Stopwatch knobInputWatch = Stopwatch.StartNew();
        private long lastKnobInputMs = -10000;
        private readonly object volSendLock = new object();
        private bool volSendQueued;
        private bool volSendPending;
        private float pendingVolDb;
        private const string AppVersion = "0.2.3";
        private bool pendingVolMute;
        private bool pendingMuteOnly;
        private bool pendingSendLock;
        private bool pendingLockState;

        public MainForm()
        {
            Text = "NCM → Foobar 音频桥接控制台 " + AppVersion;
            ClientSize = new Size(980, 660);
            MinimumSize = new Size(980, 660);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = UiTheme.BgCanvas;
            ForeColor = UiTheme.TextPrimary;
            try
            {
                this.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }
            BuildUi();
            Load += delegate { UiTheme.EnableDarkTitleBar(Handle); OnLoadUi(); };
            FormClosing += OnFormClosing;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiTheme.EnableDarkTitleBar(Handle);
        }

        private void BuildUi()
        {
            Panel pnlSidebar = new Panel();
            pnlSidebar.Dock = DockStyle.Left;
            pnlSidebar.Width = 188;
            pnlSidebar.BackColor = UiTheme.BgSidebar;
            Controls.Add(pnlSidebar);

            Panel sidebarBorder = new Panel();
            sidebarBorder.Dock = DockStyle.Right;
            sidebarBorder.Width = 1;
            sidebarBorder.BackColor = UiTheme.BorderSubtle;
            pnlSidebar.Controls.Add(sidebarBorder);

            Label lblBrand = new Label();
            lblBrand.Location = new Point(16, 18);
            lblBrand.Size = new Size(156, 24);
            lblBrand.Font = new Font(Font.FontFamily, 12.0f, FontStyle.Bold);
            lblBrand.ForeColor = UiTheme.TextPrimary;
            lblBrand.Text = "NCM → Foobar";
            pnlSidebar.Controls.Add(lblBrand);

            Label lblSubBrand = new Label();
            lblSubBrand.Location = new Point(16, 44);
            lblSubBrand.Size = new Size(156, 18);
            lblSubBrand.Font = new Font(Font.FontFamily, 8.25f);
            lblSubBrand.ForeColor = UiTheme.TextMuted;
            lblSubBrand.Text = "Hi-Fi 无损音频桥接台";
            pnlSidebar.Controls.Add(lblSubBrand);

            badgeSidebarBridge = new StatusBadge();
            badgeSidebarBridge.BackColor = UiTheme.BgSidebar;
            badgeSidebarBridge.Location = new Point(16, 70);
            badgeSidebarBridge.Size = new Size(154, 24);
            badgeSidebarBridge.SetBadge("正在检测…", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
            pnlSidebar.Controls.Add(badgeSidebarBridge);

            Panel divider = new Panel();
            divider.Location = new Point(16, 106);
            divider.Size = new Size(156, 1);
            divider.BackColor = UiTheme.BorderSubtle;
            pnlSidebar.Controls.Add(divider);

            navHome = AddNavButton(pnlSidebar, 120, "◈", "控制台", delegate { SwitchPage(0); });
            navSettings = AddNavButton(pnlSidebar, 166, "⚙", "设置", delegate { SwitchPage(1); });
            navDiag = AddNavButton(pnlSidebar, 212, "◉", "诊断", delegate { SwitchPage(2); });
            navHelp = AddNavButton(pnlSidebar, 258, "?", "使用说明", delegate { SwitchPage(3); });

            lblSidebarPorts = new Label();
            lblSidebarPorts.Location = new Point(16, 598);
            lblSidebarPorts.Size = new Size(156, 46);
            lblSidebarPorts.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            lblSidebarPorts.Font = new Font(Font.FontFamily, 8.0f);
            lblSidebarPorts.ForeColor = UiTheme.TextMuted;
            lblSidebarPorts.Text = "v" + AppVersion + "\r\n端口 37391 / 37392";
            pnlSidebar.Controls.Add(lblSidebarPorts);

            Panel pnlContent = new Panel();
            pnlContent.Dock = DockStyle.Fill;
            pnlContent.BackColor = UiTheme.BgCanvas;
            Controls.Add(pnlContent);
            pnlContent.BringToFront();

            pnlHome = new Panel();
            pnlHome.Dock = DockStyle.Fill;
            pnlHome.BackColor = UiTheme.BgCanvas;
            pnlContent.Controls.Add(pnlHome);

            pnlSettings = new Panel();
            pnlSettings.Dock = DockStyle.Fill;
            pnlSettings.BackColor = UiTheme.BgCanvas;
            pnlContent.Controls.Add(pnlSettings);

            pnlDiag = new Panel();
            pnlDiag.Dock = DockStyle.Fill;
            pnlDiag.BackColor = UiTheme.BgCanvas;
            pnlContent.Controls.Add(pnlDiag);

            pnlHelp = new Panel();
            pnlHelp.Dock = DockStyle.Fill;
            pnlHelp.BackColor = UiTheme.BgCanvas;
            pnlContent.Controls.Add(pnlHelp);

            BuildHomePage();
            BuildSettingsPage();
            BuildDiagPage();
            BuildHelpPage();

            SwitchPage(0);
        }

        private SidebarNavButton AddNavButton(Control parent, int y, string glyph, string text, EventHandler onClick)
        {
            SidebarNavButton btn = new SidebarNavButton();
            btn.Location = new Point(14, y);
            btn.Size = new Size(160, 40);
            btn.Glyph = glyph;
            btn.Text = text;
            btn.Click += onClick;
            parent.Controls.Add(btn);
            return btn;
        }

        private void SwitchPage(int index)
        {
            navHome.Selected = (index == 0);
            navSettings.Selected = (index == 1);
            navDiag.Selected = (index == 2);
            navHelp.Selected = (index == 3);

            pnlHome.Visible = (index == 0);
            pnlSettings.Visible = (index == 1);
            pnlDiag.Visible = (index == 2);
            pnlHelp.Visible = (index == 3);
        }

        private void BuildHomePage()
        {
            RoundedCard crdOverview = CreateCard(pnlHome, 18, 16, 756, 154, "系统状态总览", UiTheme.BgCard);

            RoundedCard crdNcm = CreateCard(crdOverview, 16, 40, 234, 98, "", UiTheme.BgSubCard);
            crdNcm.BackColor = UiTheme.BgCard;
            AddCardLabel(crdNcm, "网易云音乐", 12, 12, 108, true);
            badgeNcm = AddBadge(crdNcm, 126, 10, 96);
            lblNcmMeta = AddSubLabel(crdNcm, 12, 42, 150, 44, "检测中...");
            AddModernButton(crdNcm, "启动", 168, 56, 54, 28, ButtonKind.Secondary, UiTheme.BgSubCard, btnLaunchNcm_Click);

            RoundedCard crdFoobar = CreateCard(crdOverview, 262, 40, 234, 98, "", UiTheme.BgSubCard);
            crdFoobar.BackColor = UiTheme.BgCard;
            AddCardLabel(crdFoobar, "foobar2000", 12, 12, 108, true);
            badgeFoobar = AddBadge(crdFoobar, 126, 10, 96);
            lblFoobarMeta = AddSubLabel(crdFoobar, 12, 42, 150, 44, "检测中...");
            AddModernButton(crdFoobar, "启动", 168, 56, 54, 28, ButtonKind.Secondary, UiTheme.BgSubCard, btnLaunchFoobar_Click);

            RoundedCard crdBridge = CreateCard(crdOverview, 508, 40, 232, 98, "", UiTheme.BgSubCard);
            crdBridge.BackColor = UiTheme.BgCard;
            AddCardLabel(crdBridge, "音频桥接", 12, 12, 94, true);
            badgeBridge = AddBadge(crdBridge, 112, 10, 108);
            lblBridgeMeta = AddSubLabel(crdBridge, 12, 42, 208, 44, "检测中...");

            RoundedCard crdAudio = CreateCard(pnlHome, 18, 184, 756, 290, "总音量控制与实时分贝估算（支持独占模式 / ASIO）", UiTheme.BgCard);

            volumeKnob = new VolumeKnobControl();
            volumeKnob.BackColor = UiTheme.BgCard;
            volumeKnob.Location = new Point(18, 44);
            volumeKnob.Size = new Size(148, 148);
            volumeKnob.ValueChanged += volumeKnob_ValueChanged;
            volumeKnob.MuteToggled += delegate { ToggleMasterMute(); };
            crdAudio.Controls.Add(volumeKnob);

            Label lblKnobHint = new Label();
            lblKnobHint.Location = new Point(12, 198);
            lblKnobHint.Size = new Size(160, 38);
            lblKnobHint.TextAlign = ContentAlignment.TopCenter;
            lblKnobHint.Font = new Font(Font.FontFamily, 8.0f);
            lblKnobHint.ForeColor = UiTheme.TextMuted;
            lblKnobHint.Text = "上下拖动 · 滚轮微调\r\n双击旋钮静音";
            crdAudio.Controls.Add(lblKnobHint);

            RoundedCard crdDbfs = CreateCard(crdAudio, 182, 42, 272, 84, "", UiTheme.BgSubCard);
            crdDbfs.BackColor = UiTheme.BgCard;
            AddCardLabel(crdDbfs, "数字输出电平", 12, 10, 112, false);
            badgeSource = AddBadge(crdDbfs, 134, 8, 126);
            badgeSource.SetBadge("等待播放", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
            lblDbfsBig = new Label();
            lblDbfsBig.Location = new Point(12, 34);
            lblDbfsBig.Size = new Size(248, 24);
            lblDbfsBig.Font = new Font(Font.FontFamily, 11.0f, FontStyle.Bold);
            lblDbfsBig.ForeColor = UiTheme.TextPrimary;
            lblDbfsBig.BackColor = UiTheme.BgSubCard;
            lblDbfsBig.Text = "-- dBFS";
            crdDbfs.Controls.Add(lblDbfsBig);
            lblDbfsSub = AddSubLabel(crdDbfs, 12, 60, 248, 18, "无活动音频信号");

            RoundedCard crdSpl = CreateCard(crdAudio, 466, 42, 272, 84, "", UiTheme.BgSubCard);
            crdSpl.BackColor = UiTheme.BgCard;
            AddCardLabel(crdSpl, "估算听音分贝", 12, 10, 120, false);
            badgeSplLevel = AddBadge(crdSpl, 152, 8, 108);
            badgeSplLevel.SetBadge("静默", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
            lblSplBig = new Label();
            lblSplBig.Location = new Point(12, 34);
            lblSplBig.Size = new Size(248, 24);
            lblSplBig.Font = new Font(Font.FontFamily, 12.0f, FontStyle.Bold);
            lblSplBig.ForeColor = UiTheme.AccentCyan;
            lblSplBig.BackColor = UiTheme.BgSubCard;
            lblSplBig.Text = "≈ -- dB SPL";
            crdSpl.Controls.Add(lblSplBig);
            lblSplSub = AddSubLabel(crdSpl, 12, 60, 248, 18, "当前满幅上限: ≈ -- dB SPL");

            levelBar = new AudioLevelBar();
            levelBar.BackColor = UiTheme.BgCard;
            levelBar.Location = new Point(182, 136);
            levelBar.Size = new Size(556, 34);
            crdAudio.Controls.Add(levelBar);

            lblVolSummary = new Label();
            lblVolSummary.Location = new Point(182, 178);
            lblVolSummary.Size = new Size(556, 20);
            lblVolSummary.ForeColor = UiTheme.TextSecondary;
            lblVolSummary.BackColor = UiTheme.BgCard;
            lblVolSummary.Text = "总音量: 55% (-19.6 dB) | 等待检测播放器...";
            crdAudio.Controls.Add(lblVolSummary);

            btnMuteToggle = AddModernButton(crdAudio, "静音", 182, 206, 90, 32, ButtonKind.Secondary, UiTheme.BgCard, delegate { ToggleMasterMute(); });
            AddModernButton(crdAudio, "匹配系统音量", 280, 206, 118, 32, ButtonKind.Secondary, UiTheme.BgCard, btnMatchSystemVol_Click);
            AddModernButton(crdAudio, "解除网易云静音", 406, 206, 128, 32, ButtonKind.Ghost, UiTheme.BgCard, btnUnmuteNcm_Click);

            Label lblRefSpl = new Label();
            lblRefSpl.AutoSize = true;
            lblRefSpl.Location = new Point(544, 213);
            lblRefSpl.ForeColor = UiTheme.TextSecondary;
            lblRefSpl.BackColor = UiTheme.BgCard;
            lblRefSpl.Text = "0dBFS参考:";
            crdAudio.Controls.Add(lblRefSpl);

            numRefSpl = new NumericUpDown();
            numRefSpl.Location = new Point(620, 209);
            numRefSpl.Size = new Size(58, 24);
            numRefSpl.BackColor = UiTheme.BgInput;
            numRefSpl.ForeColor = UiTheme.TextPrimary;
            numRefSpl.BorderStyle = BorderStyle.FixedSingle;
            numRefSpl.Minimum = 60;
            numRefSpl.Maximum = 120;
            numRefSpl.Value = 85;
            numRefSpl.ValueChanged += delegate { SaveSettingsFromUi(); UpdateVolumeSummaryLabel(); };
            crdAudio.Controls.Add(numRefSpl);

            Label lblRefUnit = new Label();
            lblRefUnit.AutoSize = true;
            lblRefUnit.Location = new Point(682, 213);
            lblRefUnit.ForeColor = UiTheme.TextMuted;
            lblRefUnit.BackColor = UiTheme.BgCard;
            lblRefUnit.Text = "dB SPL";
            crdAudio.Controls.Add(lblRefUnit);

            chkLockVolume = new CheckBox();
            chkLockVolume.AutoSize = true;
            chkLockVolume.Location = new Point(182, 250);
            chkLockVolume.ForeColor = UiTheme.TextSecondary;
            chkLockVolume.BackColor = UiTheme.BgCard;
            chkLockVolume.Text = "锁定旋钮音量（防 foobar2000 切回前台时重置到 100%）";
            chkLockVolume.CheckedChanged += chkLockVolume_CheckedChanged;
            crdAudio.Controls.Add(chkLockVolume);

            RoundedCard crdActions = CreateCard(pnlHome, 18, 488, 756, 152, "桥接控制", UiTheme.BgCard);

            btnToggleBridge = AddModernButton(crdActions, "安装并启用桥接", 16, 44, 340, 48, ButtonKind.Primary, UiTheme.BgCard, btnToggleBridge_Click);
            btnToggleBridge.Font = new Font(Font.FontFamily, 10.0f, FontStyle.Bold);
            btnInstall = AddModernButton(crdActions, "安装 / 更新桥接文件", 368, 44, 220, 48, ButtonKind.Secondary, UiTheme.BgCard, btnInstall_Click);
            AddModernButton(crdActions, "刷新状态", 600, 44, 140, 48, ButtonKind.Ghost, UiTheme.BgCard, btnRefresh_Click);

            Label lblHomeTip = new Label();
            lblHomeTip.Location = new Point(16, 104);
            lblHomeTip.Size = new Size(724, 36);
            lblHomeTip.Font = new Font(Font.FontFamily, 8.25f);
            lblHomeTip.ForeColor = UiTheme.TextMuted;
            lblHomeTip.BackColor = UiTheme.BgCard;
            lblHomeTip.Text = "首次安装后文件常驻保留，后续点左侧主按钮即可秒级切换原声 / foobar2000 输出（无需重启播放器）。\r\n打开本管理器时自动启用桥接，关闭时自动停用并恢复网易云原声；任意主机版本默认直接允许桥接。";
            crdActions.Controls.Add(lblHomeTip);
        }

        private void BuildSettingsPage()
        {
            RoundedCard crdPaths = CreateCard(pnlSettings, 18, 16, 756, 244, "播放器路径与目录", UiTheme.BgCard);
            txtNcm = AddPathRow(crdPaths, 46, "网易云音乐 (cloudmusic.exe):", false);
            txtFoobar = AddPathRow(crdPaths, 82, "foobar2000 (foobar2000.exe):", false);
            txtProfile = AddPathRow(crdPaths, 118, "foobar2000 配置目录:", true);
            txtBetter = AddPathRow(crdPaths, 154, "BetterNCM 数据目录:", true);

            AddModernButton(crdPaths, "自动检测并填充", 196, 194, 152, 32, ButtonKind.Primary, UiTheme.BgCard, btnDetect_Click);
            AddModernButton(crdPaths, "打开 foobar 组件目录", 360, 194, 176, 32, ButtonKind.Secondary, UiTheme.BgCard, btnOpenProfile_Click);
            AddModernButton(crdPaths, "打开 BetterNCM 目录", 548, 194, 176, 32, ButtonKind.Secondary, UiTheme.BgCard, btnOpenBetter_Click);

            RoundedCard crdBehavior = CreateCard(pnlSettings, 18, 274, 756, 260, "启停开关与联动行为", UiTheme.BgCard);

            chkAutoEnableOnStart = AddDarkCheckBox(crdBehavior, 16, 44, "打开本管理器时自动启用桥接（文件已安装时无需重启播放器）");
            chkDisableBridgeOnExit = AddDarkCheckBox(crdBehavior, 16, 72, "关闭本管理器时自动停用桥接（保留文件不删除，立即恢复网易云原声）");

            Label lblExit = new Label();
            lblExit.AutoSize = true;
            lblExit.Location = new Point(16, 106);
            lblExit.ForeColor = UiTheme.TextSecondary;
            lblExit.BackColor = UiTheme.BgCard;
            lblExit.Text = "关闭本管理器时，同时结束以下播放器：";
            crdBehavior.Controls.Add(lblExit);

            chkCloseNcm = AddDarkCheckBox(crdBehavior, 16, 132, "网易云音乐 (cloudmusic.exe)");
            chkCloseFoobar = AddDarkCheckBox(crdBehavior, 280, 132, "foobar2000 (foobar2000.exe)");
            chkLinkClosePlayers = AddDarkCheckBox(crdBehavior, 16, 162, "播放器联动关闭：关闭网易云音乐或 foobar2000 任意一方时，自动关闭另一方并解除网易云静音");

            Label lblExitNote = new Label();
            lblExitNote.AutoSize = true;
            lblExitNote.Location = new Point(16, 190);
            lblExitNote.Font = new Font(Font.FontFamily, 8.25f);
            lblExitNote.ForeColor = UiTheme.TextMuted;
            lblExitNote.BackColor = UiTheme.BgCard;
            lblExitNote.Text = "注意：退出联动会先停用桥接并关闭 foobar2000，清除混音器静音后再关闭网易云音乐。";
            crdBehavior.Controls.Add(lblExitNote);

            AddModernButton(crdBehavior, "彻底卸载桥接（删除文件）", 16, 214, 216, 32, ButtonKind.Danger, UiTheme.BgCard, btnRestore_Click);

            RoundedCard crdCompatNote = CreateCard(pnlSettings, 18, 548, 756, 92, "版本兼容性说明", UiTheme.BgCard);
            Label lblCompatNote = new Label();
            lblCompatNote.Location = new Point(16, 40);
            lblCompatNote.Size = new Size(724, 42);
            lblCompatNote.ForeColor = UiTheme.TextSecondary;
            lblCompatNote.BackColor = UiTheme.BgCard;
            lblCompatNote.Text = "已默认允许所有网易云音乐与 foobar2000 版本直接安装并启用桥接，无需手动确认版本限制。\r\n超清母带（jymaster）仅适配 3.1.38.205386 的本地模型 DLL，其余版本会自动无损回退至普通 FLAC 解码。";
            crdCompatNote.Controls.Add(lblCompatNote);
        }

        private void BuildDiagPage()
        {
            RoundedCard crdDiagTop = CreateCard(pnlDiag, 18, 16, 756, 294, "断音诊断（WPR 抓取器，默认关闭）", UiTheme.BgCard);

            txtDiagInfo = new TextBox();
            txtDiagInfo.Multiline = true;
            txtDiagInfo.ReadOnly = true;
            txtDiagInfo.ScrollBars = ScrollBars.Vertical;
            txtDiagInfo.WordWrap = true;
            txtDiagInfo.BackColor = UiTheme.BgInput;
            txtDiagInfo.ForeColor = UiTheme.TextSecondary;
            txtDiagInfo.BorderStyle = BorderStyle.FixedSingle;
            txtDiagInfo.Location = new Point(16, 42);
            txtDiagInfo.Size = new Size(724, 188);
            crdDiagTop.Controls.Add(txtDiagInfo);

            AddModernButton(crdDiagTop, "开始断音捕获", 16, 244, 134, 34, ButtonKind.Primary, UiTheme.BgCard, btnStartCapture_Click);
            AddModernButton(crdDiagTop, "停止并生成诊断包", 158, 244, 148, 34, ButtonKind.Secondary, UiTheme.BgCard, btnStopCapture_Click);
            AddModernButton(crdDiagTop, "打开诊断包目录", 314, 244, 134, 34, ButtonKind.Ghost, UiTheme.BgCard, btnOpenCaptures_Click);
            AddModernButton(crdDiagTop, "打开桥接事件日志", 456, 244, 142, 34, ButtonKind.Ghost, UiTheme.BgCard, btnOpenBridgeLog_Click);
            AddModernButton(crdDiagTop, "打开诊断根目录", 606, 244, 134, 34, ButtonKind.Ghost, UiTheme.BgCard, btnOpenDiagRoot_Click);

            RoundedCard crdDiagGuide = CreateCard(pnlDiag, 18, 324, 756, 316, "使用步骤与判读原则", UiTheme.BgCard);
            Label lblDiagHelp = new Label();
            lblDiagHelp.Location = new Point(16, 42);
            lblDiagHelp.Size = new Size(724, 260);
            lblDiagHelp.ForeColor = UiTheme.TextSecondary;
            lblDiagHelp.BackColor = UiTheme.BgCard;
            lblDiagHelp.Text =
                "使用步骤：\r\n" +
                "1. 点击“开始断音捕获”，保持弹出的 PowerShell 窗口运行。\r\n" +
                "2. 正常使用网易云播放；听到断音后立刻回到抓取窗口按 Enter。\r\n" +
                "3. 诊断包生成在 %LOCALAPPDATA%\\FiosLivetube-NCMtoFB\\diagnostics\\captures。\r\n" +
                "4. 抓取器不会保存 PCM 音频、歌曲内容或带签名的资源 URL。\r\n\r\n" +
                "判读原则：\r\n" +
                "- decoder 出现长间隔：源读取或解码链路可能饥饿。\r\n" +
                "- decoder 连续而 foobar-output 出现长间隔：DSP / foobar 输出调度链路可疑。\r\n" +
                "- 两者连续、输出同期非静音且 ETW 报告 glitch：Windows 音频引擎、独占端点或驱动链路可疑。\r\n" +
                "- 输出同期样本接近全零：中断发生在送入设备之前。\r\n\r\n" +
                "桥接事件日志（bridge-events.jsonl）只在捕获标记存在时由 foobar2000 组件写入。";
            crdDiagGuide.Controls.Add(lblDiagHelp);
        }

        private void BuildHelpPage()
        {
            RoundedCard crdHelp = CreateCard(pnlHelp, 18, 16, 756, 624, "使用说明与架构概述", UiTheme.BgCard);

            txtHelp = new TextBox();
            txtHelp.Multiline = true;
            txtHelp.ReadOnly = true;
            txtHelp.ScrollBars = ScrollBars.Vertical;
            txtHelp.BackColor = UiTheme.BgInput;
            txtHelp.ForeColor = UiTheme.TextPrimary;
            txtHelp.BorderStyle = BorderStyle.FixedSingle;
            txtHelp.Location = new Point(16, 44);
            txtHelp.Size = new Size(724, 562);
            txtHelp.Text = HelpText();
            crdHelp.Controls.Add(txtHelp);
        }

        private RoundedCard CreateCard(Control parent, int x, int y, int width, int height, string title, Color cardBg)
        {
            RoundedCard card = new RoundedCard();
            card.Location = new Point(x, y);
            card.Size = new Size(width, height);
            card.Title = title;
            card.CardBackColor = cardBg;
            card.BackColor = UiTheme.BgCanvas;
            parent.Controls.Add(card);
            return card;
        }

        private Label AddCardLabel(Control parent, string text, int x, int y, int width, bool bold)
        {
            Label lbl = new Label();
            lbl.Location = new Point(x, y);
            lbl.Size = new Size(width, 20);
            lbl.Text = text;
            lbl.ForeColor = bold ? UiTheme.TextPrimary : UiTheme.TextSecondary;
            lbl.BackColor = UiTheme.BgSubCard;
            if (bold) lbl.Font = new Font(Font.FontFamily, 9.5f, FontStyle.Bold);
            parent.Controls.Add(lbl);
            return lbl;
        }

        private Label AddSubLabel(Control parent, int x, int y, int width, int height, string text)
        {
            Label lbl = new Label();
            lbl.Location = new Point(x, y);
            lbl.Size = new Size(width, height);
            lbl.Font = new Font(Font.FontFamily, 8.25f);
            lbl.ForeColor = UiTheme.TextMuted;
            lbl.BackColor = UiTheme.BgSubCard;
            lbl.Text = text;
            parent.Controls.Add(lbl);
            return lbl;
        }

        private StatusBadge AddBadge(Control parent, int x, int y, int width)
        {
            StatusBadge badge = new StatusBadge();
            badge.Location = new Point(x, y);
            badge.Size = new Size(width, 24);
            badge.BackColor = UiTheme.BgSubCard;
            parent.Controls.Add(badge);
            return badge;
        }

        private ModernButton AddModernButton(Control parent, string text, int x, int y, int width, int height, ButtonKind kind, Color outerBg, EventHandler handler)
        {
            ModernButton btn = new ModernButton();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.Kind = kind;
            btn.BackColor = outerBg;
            btn.Click += handler;
            parent.Controls.Add(btn);
            return btn;
        }

        private CheckBox AddDarkCheckBox(Control parent, int x, int y, string text)
        {
            CheckBox chk = new CheckBox();
            chk.AutoSize = true;
            chk.Location = new Point(x, y);
            chk.Text = text;
            chk.ForeColor = UiTheme.TextPrimary;
            chk.BackColor = UiTheme.BgCard;
            parent.Controls.Add(chk);
            return chk;
        }

        private TextBox AddPathRow(Control parent, int y, string labelText, bool folder)
        {
            Label lbl = new Label();
            lbl.Text = labelText;
            lbl.AutoSize = true;
            lbl.Location = new Point(16, y + 4);
            lbl.ForeColor = UiTheme.TextSecondary;
            lbl.BackColor = UiTheme.BgCard;
            parent.Controls.Add(lbl);

            TextBox tb = new TextBox();
            tb.Location = new Point(196, y);
            tb.Size = new Size(458, 24);
            tb.BackColor = UiTheme.BgInput;
            tb.ForeColor = UiTheme.TextPrimary;
            tb.BorderStyle = BorderStyle.FixedSingle;
            parent.Controls.Add(tb);

            ModernButton btn = new ModernButton();
            btn.Text = "浏览…";
            btn.Location = new Point(664, y - 1);
            btn.Size = new Size(76, 26);
            btn.Kind = ButtonKind.Secondary;
            btn.BackColor = UiTheme.BgCard;
            if (folder) btn.Click += delegate { BrowseFolder(tb); };
            else btn.Click += delegate { BrowseFile(tb); };
            parent.Controls.Add(btn);
            return tb;
        }

        private void BrowseFile(TextBox tb)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*";
                dlg.Title = "选择播放器可执行文件";
                if (!string.IsNullOrWhiteSpace(tb.Text) && File.Exists(tb.Text))
                    dlg.InitialDirectory = Path.GetDirectoryName(tb.Text);
                if (dlg.ShowDialog(this) == DialogResult.OK) tb.Text = dlg.FileName;
            }
        }

        private void BrowseFolder(TextBox tb)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择目录";
                if (!string.IsNullOrWhiteSpace(tb.Text) && Directory.Exists(tb.Text))
                    dlg.SelectedPath = tb.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK) tb.Text = dlg.SelectedPath;
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (closingApplied) return;
            closingApplied = true;
            suppressLinkClose = true;
            if (uiTimer != null) uiTimer.Stop();
            if (meterTimer != null) meterTimer.Stop();
            SaveSettingsFromUi();
            try
            {
                if (chkDisableBridgeOnExit != null && chkDisableBridgeOnExit.Checked)
                {
                    BridgeService.SetBridgeEnabled(false);
                }
                bool closeNcm = chkCloseNcm != null && chkCloseNcm.Checked;
                bool closeFoobar = chkCloseFoobar != null && chkCloseFoobar.Checked;
                if (closeNcm || closeFoobar)
                {
                    string message;
                    BridgeService.CloseSelectedHosts(closeNcm, closeFoobar, 1500, out message);
                }
                else if (!BridgeService.HasProcess("foobar2000") || !BridgeService.IsBridgeEnabled())
                {
                    int liveUnmuted;
                    int regCleared;
                    AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
                }
            }
            catch { }
        }

        private void OnLoadUi()
        {
            ManagerSettings s = BridgeService.LoadSettings();
            Detection auto = BridgeService.Detect("", "", "", "");
            txtNcm.Text = string.IsNullOrEmpty(s.NcmExe) ? auto.NcmExe : s.NcmExe;
            txtFoobar.Text = string.IsNullOrEmpty(s.FoobarExe) ? auto.FoobarExe : s.FoobarExe;
            txtProfile.Text = string.IsNullOrEmpty(s.FoobarProfileRoot) ? auto.FoobarProfileRoot : s.FoobarProfileRoot;
            txtBetter.Text = string.IsNullOrEmpty(s.BetterNcmRoot) ? auto.BetterNcmRoot : s.BetterNcmRoot;
            chkCloseNcm.Checked = s.CloseNcmOnExit;
            chkCloseFoobar.Checked = s.CloseFoobarOnExit;
            chkLinkClosePlayers.Checked = s.LinkClosePlayers;
            chkAutoEnableOnStart.Checked = s.AutoEnableOnStart;
            chkDisableBridgeOnExit.Checked = s.DisableBridgeOnExit;
            chkLockVolume.Checked = s.LockMasterVolume;
            volumeKnob.SetValueSilent(s.MasterVolumePercent);
            masterMuted = s.MasterMuted;
            volumeKnob.Muted = masterMuted;
            if (btnMuteToggle != null)
            {
                btnMuteToggle.Text = masterMuted ? "取消静音" : "静音";
                btnMuteToggle.Kind = masterMuted ? ButtonKind.Danger : ButtonKind.Secondary;
            }
            if (numRefSpl != null)
            {
                decimal refVal = (decimal)Math.Max(60.0f, Math.Min(120.0f, s.ReferenceSplDb));
                numRefSpl.Value = refVal;
            }
            SaveSettingsFromUi();

            Detection initial = CurrentDetection();
            bool filesReady = initial.LoaderInstalled && initial.PluginInstalled && initial.ComponentInstalled && initial.ComponentMatches;
            if (s.AutoEnableOnStart && filesReady)
            {
                BridgeService.SetBridgeEnabled(true);
            }
            if (!BridgeService.IsBridgeEnabled() || !initial.FoobarRunning || !initial.ComponentInstalled || !initial.LoaderInstalled || !initial.PluginInstalled)
            {
                int liveUnmuted;
                int regCleared;
                AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
            }
            lastFoobarRunning = initial.FoobarRunning;
            lastNcmRunning = initial.NcmRunning;
            lastBridgeListening = initial.BridgeListening;
            UpdateAllStatus();
            UpdateVolumeSummaryLabel();

            uiTimer = new Timer();
            uiTimer.Interval = 1200;
            uiTimer.Tick += delegate { UpdateAllStatus(); };
            uiTimer.Start();

            meterTimer = new Timer();
            meterTimer.Interval = 150;
            meterTimer.Tick += delegate { PollAudioTelemetryAsync(); };
            meterTimer.Start();
        }

        private Detection CurrentDetection()
        {
            return BridgeService.Detect(txtNcm.Text.Trim(), txtFoobar.Text.Trim(), txtProfile.Text.Trim(), txtBetter.Text.Trim());
        }

        private void SaveSettingsFromUi()
        {
            if (txtNcm == null) return;
            ManagerSettings s = new ManagerSettings();
            s.NcmExe = txtNcm.Text.Trim();
            s.FoobarExe = txtFoobar.Text.Trim();
            s.FoobarProfileRoot = txtProfile.Text.Trim();
            s.BetterNcmRoot = txtBetter.Text.Trim();
            s.CloseNcmOnExit = chkCloseNcm != null && chkCloseNcm.Checked;
            s.CloseFoobarOnExit = chkCloseFoobar != null && chkCloseFoobar.Checked;
            s.LinkClosePlayers = chkLinkClosePlayers != null && chkLinkClosePlayers.Checked;
            s.AutoEnableOnStart = chkAutoEnableOnStart == null || chkAutoEnableOnStart.Checked;
            s.DisableBridgeOnExit = chkDisableBridgeOnExit == null || chkDisableBridgeOnExit.Checked;
            s.LockMasterVolume = chkLockVolume == null || chkLockVolume.Checked;
            s.MasterVolumePercent = volumeKnob != null ? volumeKnob.Value : 55.0f;
            s.MasterMuted = masterMuted;
            s.ReferenceSplDb = numRefSpl != null ? (float)numRefSpl.Value : 85.0f;
            BridgeService.SaveSettings(s);
        }

        private void UpdateAllStatus()
        {
            try
            {
                Detection d = CurrentDetection();
                bool linkedHandled = false;
                if (!suppressLinkClose && chkLinkClosePlayers != null && chkLinkClosePlayers.Checked)
                {
                    if (lastNcmRunning && !d.NcmRunning && d.FoobarRunning)
                    {
                        linkedHandled = true;
                        string msg;
                        BridgeService.CloseSelectedHosts(false, true, 1500, out msg);
                        d = CurrentDetection();
                    }
                    else if (lastFoobarRunning && !d.FoobarRunning && d.NcmRunning)
                    {
                        linkedHandled = true;
                        string msg;
                        BridgeService.CloseSelectedHosts(true, false, 1500, out msg);
                        d = CurrentDetection();
                    }
                }
                if (!linkedHandled)
                {
                    if (lastFoobarRunning && !d.FoobarRunning)
                    {
                        int liveUnmuted;
                        int regCleared;
                        AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
                    }
                    else if (!lastNcmRunning && d.NcmRunning && !d.FoobarRunning)
                    {
                        int liveUnmuted;
                        int regCleared;
                        AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
                    }
                }
                lastFoobarRunning = d.FoobarRunning;
                lastNcmRunning = d.NcmRunning;
                lastBridgeListening = d.BridgeListening;

                UpdateStatusCards(d);
                UpdateToggleButton(d);
                UpdateDiagInfo();
                UpdateVolumeSummaryLabel();
            }
            catch { }
        }

        private void UpdateStatusCards(Detection d)
        {
            if (d.NcmRunning)
                badgeNcm.SetBadge("运行中", UiTheme.AccentGreen, Color.FromArgb(20, 44, 32), Color.FromArgb(34, 120, 68), Color.FromArgb(134, 239, 172));
            else
                badgeNcm.SetBadge("未运行", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);

            lblNcmMeta.Text = d.NcmExe.Length > 0
                ? ("版本 " + (d.NcmDisplayVersion.Length > 0 ? d.NcmDisplayVersion : "未知") + "\r\n" + Path.GetFileName(Path.GetDirectoryName(d.NcmExe)) + "\\cloudmusic.exe")
                : "未找到路径，请在“设置”中指定";

            if (d.FoobarRunning)
                badgeFoobar.SetBadge("运行中", UiTheme.AccentGreen, Color.FromArgb(20, 44, 32), Color.FromArgb(34, 120, 68), Color.FromArgb(134, 239, 172));
            else
                badgeFoobar.SetBadge("未运行", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);

            lblFoobarMeta.Text = d.FoobarExe.Length > 0
                ? ("版本 " + (d.FoobarVersion.Length > 0 ? d.FoobarVersion : "未知") + (d.FoobarPortable ? " · 便携版" : ""))
                : "未找到路径，请在“设置”中指定";

            bool filesReady = d.LoaderInstalled && d.PluginInstalled && d.ComponentInstalled && d.ComponentMatches;
            bool enabled = BridgeService.IsBridgeEnabled();
            if (!filesReady)
            {
                badgeBridge.SetBadge("待安装/更新", UiTheme.AccentAmber, Color.FromArgb(48, 36, 18), UiTheme.AccentAmber, Color.FromArgb(252, 211, 77));
                badgeSidebarBridge.SetBadge("待安装/更新", UiTheme.AccentAmber, Color.FromArgb(48, 36, 18), UiTheme.AccentAmber, Color.FromArgb(252, 211, 77));
            }
            else if (enabled && d.BridgeListening)
            {
                badgeBridge.SetBadge("已连接接管", UiTheme.AccentGreen, Color.FromArgb(20, 44, 32), Color.FromArgb(34, 120, 68), Color.FromArgb(134, 239, 172));
                badgeSidebarBridge.SetBadge("桥接运行中", UiTheme.AccentGreen, Color.FromArgb(20, 44, 32), Color.FromArgb(34, 120, 68), Color.FromArgb(134, 239, 172));
            }
            else if (enabled)
            {
                badgeBridge.SetBadge("已启用·待连", UiTheme.AccentCyan, Color.FromArgb(18, 40, 58), UiTheme.AccentBlue, Color.FromArgb(147, 197, 253));
                badgeSidebarBridge.SetBadge("已启用·待连", UiTheme.AccentCyan, Color.FromArgb(18, 40, 58), UiTheme.AccentBlue, Color.FromArgb(147, 197, 253));
            }
            else
            {
                badgeBridge.SetBadge("已停用·原声", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
                badgeSidebarBridge.SetBadge("已停用·原声", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
            }

            string fLoader = d.LoaderInstalled ? (d.LoaderMatches ? "✔" : "~") : "✖";
            string fPlugin = d.PluginInstalled ? (d.PluginMatches ? "✔" : "~") : "✖";
            string fComp = d.ComponentInstalled ? (d.ComponentMatches ? "✔" : "需更新") : "✖";
            lblBridgeMeta.Text = "加载器 " + fLoader + "  ·  插件 " + fPlugin + "  ·  组件 " + fComp + "\r\n端口 37391: " + (d.BridgeListening ? "监听中" : "未监听");
            lblSidebarPorts.Text = "v" + AppVersion + "\r\n37391 " + (d.BridgeListening ? "●" : "○") + "  |  37392 " + (lastControlConnected ? "●" : "○");
        }

        private void UpdateToggleButton(Detection d)
        {
            if (btnToggleBridge == null) return;
            bool filesReady = d.LoaderInstalled && d.PluginInstalled && d.ComponentInstalled && d.ComponentMatches;
            if (!filesReady)
            {
                btnToggleBridge.Text = "安装并启用桥接";
                btnToggleBridge.Kind = ButtonKind.Primary;
            }
            else if (BridgeService.IsBridgeEnabled())
            {
                btnToggleBridge.Text = "停用桥接（恢复网易云原声）";
                btnToggleBridge.Kind = ButtonKind.Warning;
            }
            else
            {
                btnToggleBridge.Text = "启用桥接（无需重启播放器）";
                btnToggleBridge.Kind = ButtonKind.Success;
            }
        }

        private void btnToggleBridge_Click(object sender, EventArgs e)
        {
            if (busy) return;
            Detection d = CurrentDetection();
            bool filesReady = d.LoaderInstalled && d.PluginInstalled && d.ComponentInstalled && d.ComponentMatches;
            if (!filesReady)
            {
                btnInstall_Click(sender, e);
                return;
            }
            bool nextEnabled = !BridgeService.IsBridgeEnabled();
            BridgeService.SetBridgeEnabled(nextEnabled);
            if (!nextEnabled)
            {
                float linear = masterMuted ? 0.0f : VolumeKnobControl.DbToLinear(VolumeKnobControl.PercentToDb(volumeKnob.Value));
                AudioSessions.SetProcessVolume("cloudmusic", linear, true);
            }
            UpdateAllStatus();
        }

        private void chkLockVolume_CheckedChanged(object sender, EventArgs e)
        {
            SaveSettingsFromUi();
            bool lockState = chkLockVolume != null && chkLockVolume.Checked;
            float targetDb = masterMuted ? -100.0f : VolumeKnobControl.PercentToDb(volumeKnob.Value);
            lastKnobInputMs = knobInputWatch.ElapsedMilliseconds;
            if (lastFoobarRunning)
            {
                QueueFoobarVolumeSend(targetDb, masterMuted, false, true, lockState);
            }
        }

        private void volumeKnob_ValueChanged(object sender, EventArgs e)
        {
            lastKnobInputMs = knobInputWatch.ElapsedMilliseconds;
            if (masterMuted && volumeKnob.Value > 0.5f)
            {
                masterMuted = false;
                volumeKnob.Muted = false;
                if (btnMuteToggle != null)
                {
                    btnMuteToggle.Text = "静音";
                    btnMuteToggle.Kind = ButtonKind.Secondary;
                }
            }
            ApplyMasterVolume(false);
            SaveSettingsFromUi();
        }

        private void ToggleMasterMute()
        {
            lastKnobInputMs = knobInputWatch.ElapsedMilliseconds;
            masterMuted = !masterMuted;
            if (volumeKnob != null) volumeKnob.Muted = masterMuted;
            if (btnMuteToggle != null)
            {
                btnMuteToggle.Text = masterMuted ? "取消静音" : "静音";
                btnMuteToggle.Kind = masterMuted ? ButtonKind.Danger : ButtonKind.Secondary;
            }
            ApplyMasterVolume(true);
            SaveSettingsFromUi();
        }

        private void btnMatchSystemVol_Click(object sender, EventArgs e)
        {
            float scalar;
            bool sysMuted;
            if (!AudioSessions.GetDefaultEndpointVolumeScalar(out scalar, out sysMuted))
            {
                MessageBox.Show(this, "未能读取当前默认音频设备的系统音量。", "匹配系统音量", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            float db = scalar <= 0.001f ? -100.0f : (float)(20.0 * Math.Log10(scalar));
            float pct = VolumeKnobControl.DbToPercent(db);
            lastKnobInputMs = knobInputWatch.ElapsedMilliseconds;
            masterMuted = sysMuted;
            volumeKnob.Muted = sysMuted;
            if (btnMuteToggle != null)
            {
                btnMuteToggle.Text = sysMuted ? "取消静音" : "静音";
                btnMuteToggle.Kind = sysMuted ? ButtonKind.Danger : ButtonKind.Secondary;
            }
            volumeKnob.SetValueSilent(pct);
            ApplyMasterVolume(false);
            SaveSettingsFromUi();
        }

        private void btnUnmuteNcm_Click(object sender, EventArgs e)
        {
            if (lastFoobarRunning && lastBridgeListening && BridgeService.IsBridgeEnabled())
            {
                if (MessageBox.Show(this, "检测到 foobar2000 桥接正在运行；此时解除网易云静音可能会导致双端同时出声。\r\n仍要立即解除网易云静音并清理系统混音器残留记录吗？", "解除网易云静音", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }
            int liveUnmuted;
            int regCleared;
            AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
            float linear = masterMuted ? 0.0f : VolumeKnobControl.DbToLinear(VolumeKnobControl.PercentToDb(volumeKnob.Value));
            AudioSessions.SetProcessVolume("cloudmusic", linear, true);
            MessageBox.Show(this,
                "已执行网易云静音修复：\r\n- 解除活跃音频会话静音: " + liveUnmuted + " 个\r\n- 清理 Windows 混音器持久化静音记录: " + regCleared + " 项",
                "解除网易云静音", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ApplyMasterVolume(bool muteActionOnly)
        {
            float db = masterMuted ? -100.0f : VolumeKnobControl.PercentToDb(volumeKnob.Value);
            float linear = masterMuted ? 0.0f : VolumeKnobControl.DbToLinear(db);
            bool bridgeActive = lastFoobarRunning && lastBridgeListening && BridgeService.IsBridgeEnabled();

            if (lastNcmRunning)
            {
                AudioSessions.SetProcessVolume("cloudmusic", linear, !bridgeActive);
            }
            if (lastFoobarRunning && !lastControlConnected)
            {
                AudioSessions.SetProcessVolume("foobar2000", linear, true);
            }
            if (lastFoobarRunning)
            {
                bool lockState = chkLockVolume == null || chkLockVolume.Checked;
                QueueFoobarVolumeSend(db, masterMuted, muteActionOnly, true, lockState);
            }
            lastSyncedFbDb = db;
            UpdateVolumeSummaryLabel();
        }

        private void QueueFoobarVolumeSend(float db, bool muteState, bool muteOnly, bool sendLock, bool lockState)
        {
            lock (volSendLock)
            {
                pendingVolDb = db;
                pendingVolMute = muteState;
                pendingMuteOnly = muteOnly;
                if (sendLock)
                {
                    pendingSendLock = true;
                    pendingLockState = lockState;
                }
                volSendPending = true;
                if (volSendQueued) return;
                volSendQueued = true;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                for (;;)
                {
                    float targetDb;
                    bool targetMute;
                    bool onlyMute;
                    bool doLock;
                    bool targetLock;
                    lock (volSendLock)
                    {
                        if (!volSendPending)
                        {
                            volSendQueued = false;
                            return;
                        }
                        targetDb = pendingVolDb;
                        targetMute = pendingVolMute;
                        onlyMute = pendingMuteOnly;
                        doLock = pendingSendLock;
                        targetLock = pendingLockState;
                        pendingSendLock = false;
                        volSendPending = false;
                    }

                    if (doLock)
                    {
                        FoobarControlClient.SetVolumeLock(targetLock);
                    }
                    if (onlyMute)
                    {
                        FoobarControlClient.SetMute(targetMute);
                        if (!targetMute) FoobarControlClient.SetVolumeDb(targetDb);
                    }
                    else
                    {
                        FoobarControlClient.SetVolumeDb(targetDb);
                    }
                    Thread.Sleep(25);
                }
            });
        }

        private void UpdateVolumeSummaryLabel()
        {
            if (lblVolSummary == null || volumeKnob == null) return;
            float db = masterMuted ? -100.0f : VolumeKnobControl.PercentToDb(volumeKnob.Value);
            string dbText = masterMuted ? "静音" : db.ToString("F1", CultureInfo.InvariantCulture) + " dB";
            string pctText = ((int)Math.Round(volumeKnob.Value)).ToString(CultureInfo.InvariantCulture) + "%";
            string fbText = !lastFoobarRunning
                ? "未运行"
                : (lastControlConnected ? "已连接独占控音" : "未连控音端口(请更新组件)");
            string ncmText = !lastNcmRunning
                ? "未运行"
                : ((lastFoobarRunning && lastBridgeListening && BridgeService.IsBridgeEnabled()) ? "桥接静音同步" : "独立同步音量");
            lblVolSummary.Text = "总音量: " + pctText + " (" + dbText + ")   ·   foobar2000: " + fbText + "   ·   网易云: " + ncmText;
        }

        private static string DescribeSplLevel(float spl)
        {
            if (spl < 45.0f) return "很轻";
            if (spl < 65.0f) return "偏轻/舒适";
            if (spl < 78.0f) return "舒适";
            if (spl < 86.0f) return "偏响";
            return "过响注意护耳";
        }

        private void PollAudioTelemetryAsync()
        {
            if (closingApplied || meterPollBusy) return;
            meterPollBusy = true;
            bool foobarRunning = BridgeService.HasProcess("foobar2000");
            bool ncmRunning = BridgeService.HasProcess("cloudmusic");

            ThreadPool.QueueUserWorkItem(delegate
            {
                FoobarAudioStatus fb = foobarRunning ? FoobarControlClient.QueryStatus() : new FoobarAudioStatus();
                float ncmPeak = 0.0f;
                float ncmVol = 1.0f;
                bool ncmMuted = false;
                bool hasNcmAudio = false;
                if ((!fb.Connected || !fb.SignalActive) && ncmRunning && !foobarRunning)
                {
                    hasNcmAudio = AudioSessions.GetProcessPeakLinear("cloudmusic", out ncmPeak, out ncmVol, out ncmMuted);
                }

                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke(new MethodInvoker(delegate
                        {
                            meterPollBusy = false;
                            if (closingApplied || IsDisposed) return;
                            ApplyTelemetryToUi(fb, foobarRunning, ncmRunning, hasNcmAudio, ncmPeak, ncmMuted);
                        }));
                        return;
                    }
                }
                catch { }
                meterPollBusy = false;
            });
        }

        private void ApplyTelemetryToUi(FoobarAudioStatus fb, bool foobarRunning, bool ncmRunning, bool hasNcmAudio, float ncmPeak, bool ncmMuted)
        {
            bool wasConnected = lastControlConnected;
            if (fb.Connected)
            {
                consecutiveControlFailures = 0;
                lastControlConnected = true;
            }
            else
            {
                consecutiveControlFailures++;
                if (!foobarRunning || consecutiveControlFailures >= 5)
                {
                    lastControlConnected = false;
                }
            }
            bool justConnected = !wasConnected && fb.Connected;
            lastFoobarRunning = foobarRunning;
            lastNcmRunning = ncmRunning;

            bool lockEnabled = chkLockVolume == null || chkLockVolume.Checked;
            float targetDb = masterMuted ? -100.0f : VolumeKnobControl.PercentToDb(volumeKnob.Value);

            if (justConnected)
            {
                lastKnobInputMs = knobInputWatch.ElapsedMilliseconds;
                QueueFoobarVolumeSend(targetDb, masterMuted, false, true, lockEnabled);
                lastSyncedFbDb = targetDb;
            }
            else if (fb.Connected)
            {
                long elapsedMs = knobInputWatch.ElapsedMilliseconds - lastKnobInputMs;
                float fbEffectiveDb = fb.Muted ? -100.0f : fb.VolumeDb;
                if (lockEnabled)
                {
                    if (elapsedMs > 1000 && (Math.Abs(fbEffectiveDb - targetDb) > 0.6f || !fb.VolumeLocked))
                    {
                        lastKnobInputMs = knobInputWatch.ElapsedMilliseconds;
                        QueueFoobarVolumeSend(targetDb, masterMuted, false, true, true);
                        lastSyncedFbDb = targetDb;
                    }
                }
                else if (elapsedMs > 1500)
                {
                    if (Math.Abs(fbEffectiveDb - lastSyncedFbDb) > 0.6f && Math.Abs(fbEffectiveDb - targetDb) > 0.6f)
                    {
                        lastSyncedFbDb = fbEffectiveDb;
                        masterMuted = fb.Muted;
                        volumeKnob.Muted = fb.Muted;
                        if (btnMuteToggle != null)
                        {
                            btnMuteToggle.Text = fb.Muted ? "取消静音" : "静音";
                            btnMuteToggle.Kind = fb.Muted ? ButtonKind.Danger : ButtonKind.Secondary;
                        }
                        if (!fb.Muted)
                        {
                            volumeKnob.SetValueSilent(VolumeKnobControl.DbToPercent(fb.VolumeDb));
                        }
                        if (ncmRunning)
                        {
                            float linear = fb.Muted ? 0.0f : VolumeKnobControl.DbToLinear(fb.VolumeDb);
                            AudioSessions.SetProcessVolume("cloudmusic", linear, !(foobarRunning && lastBridgeListening && BridgeService.IsBridgeEnabled()));
                        }
                        SaveSettingsFromUi();
                    }
                }
            }

            UpdateVolumeSummaryLabel();

            float refSpl = numRefSpl != null ? (float)numRefSpl.Value : 85.0f;
            float knobDb = masterMuted ? -100.0f : VolumeKnobControl.PercentToDb(volumeKnob.Value);
            float ceilingSpl = masterMuted ? 0.0f : Math.Max(0.0f, refSpl + knobDb);

            if (fb.Connected && fb.SignalActive)
            {
                float atten = fb.Muted ? -100.0f : (fb.PreVolume ? fb.VolumeDb : 0.0f);
                float effPeak = Math.Max(-100.0f, Math.Min(0.0f, fb.PeakDbfs + atten));
                float effRms = Math.Max(-100.0f, Math.Min(0.0f, fb.RmsDbfs + atten));
                float estSpl = fb.Muted ? 0.0f : Math.Max(0.0f, refSpl + effRms);
                levelBar.SetLevels(effRms, effPeak);
                badgeSource.SetBadge("foobar 真实PCM", UiTheme.AccentGreen, Color.FromArgb(20, 44, 32), Color.FromArgb(34, 120, 68), Color.FromArgb(134, 239, 172));

                if (fb.Muted)
                {
                    lblDbfsBig.Text = "-∞ dBFS (已静音)";
                    lblDbfsSub.Text = "组件内部静音中";
                    lblSplBig.Text = "0.0 dB SPL";
                    lblSplSub.Text = "当前静音状态";
                    badgeSplLevel.SetBadge("静音", UiTheme.AccentRed, Color.FromArgb(52, 24, 28), UiTheme.AccentRed, Color.FromArgb(254, 202, 202));
                }
                else
                {
                    lblDbfsBig.Text = string.Format(CultureInfo.InvariantCulture, "RMS {0:F1} dBFS", effRms);
                    lblDbfsSub.Text = string.Format(CultureInfo.InvariantCulture, "瞬时峰值 Peak: {0:F1} dBFS", effPeak);
                    lblSplBig.Text = string.Format(CultureInfo.InvariantCulture, "≈ {0:F1} dB SPL", estSpl);
                    lblSplSub.Text = string.Format(CultureInfo.InvariantCulture, "当前满幅上限: ≈ {0:F1} dB SPL", ceilingSpl);
                    SetSplBadge(estSpl);
                }
            }
            else if (hasNcmAudio && !ncmMuted && ncmPeak > 1.0e-5f)
            {
                float peakDbfs = (float)(20.0 * Math.Log10(ncmPeak));
                float estRmsDbfs = Math.Max(-100.0f, peakDbfs - 3.0f);
                float estSpl = Math.Max(0.0f, refSpl + estRmsDbfs);
                levelBar.SetLevels(estRmsDbfs, peakDbfs);
                badgeSource.SetBadge("网易云系统混音", UiTheme.AccentCyan, Color.FromArgb(18, 40, 58), UiTheme.AccentBlue, Color.FromArgb(147, 197, 253));
                lblDbfsBig.Text = string.Format(CultureInfo.InvariantCulture, "Peak {0:F1} dBFS", peakDbfs);
                lblDbfsSub.Text = string.Format(CultureInfo.InvariantCulture, "估算 RMS: {0:F1} dBFS", estRmsDbfs);
                lblSplBig.Text = string.Format(CultureInfo.InvariantCulture, "≈ {0:F1} dB SPL", estSpl);
                lblSplSub.Text = string.Format(CultureInfo.InvariantCulture, "当前满幅上限: ≈ {0:F1} dB SPL", ceilingSpl);
                SetSplBadge(estSpl);
            }
            else
            {
                levelBar.SetLevels(-100.0f, -100.0f);
                badgeSource.SetBadge("等待播放", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
                if (masterMuted)
                {
                    lblDbfsBig.Text = "-∞ dBFS";
                    lblDbfsSub.Text = "旋钮已静音";
                    lblSplBig.Text = "0.0 dB SPL";
                    lblSplSub.Text = "点击“取消静音”恢复输出";
                    badgeSplLevel.SetBadge("静音", UiTheme.AccentRed, Color.FromArgb(52, 24, 28), UiTheme.AccentRed, Color.FromArgb(254, 202, 202));
                }
                else
                {
                    lblDbfsBig.Text = "-- dBFS";
                    lblDbfsSub.Text = "静默 / 暂停或未播放";
                    lblSplBig.Text = "≈ -- dB SPL";
                    lblSplSub.Text = string.Format(CultureInfo.InvariantCulture, "当前满幅上限: ≈ {0:F1} dB SPL", ceilingSpl);
                    badgeSplLevel.SetBadge("静默", UiTheme.TextMuted, Color.FromArgb(30, 36, 48), UiTheme.BorderSubtle, UiTheme.TextSecondary);
                }
            }
        }

        private void SetSplBadge(float estSpl)
        {
            string desc = DescribeSplLevel(estSpl);
            if (estSpl >= 86.0f)
            {
                badgeSplLevel.SetBadge(desc, UiTheme.AccentRed, Color.FromArgb(52, 24, 28), UiTheme.AccentRed, Color.FromArgb(254, 202, 202));
            }
            else if (estSpl >= 78.0f)
            {
                badgeSplLevel.SetBadge(desc, UiTheme.AccentAmber, Color.FromArgb(48, 36, 18), UiTheme.AccentAmber, Color.FromArgb(252, 211, 77));
            }
            else
            {
                badgeSplLevel.SetBadge(desc, UiTheme.AccentGreen, Color.FromArgb(20, 44, 32), Color.FromArgb(34, 120, 68), Color.FromArgb(134, 239, 172));
            }
        }

        private void UpdateDiagInfo()
        {
            if (txtDiagInfo == null) return;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("诊断根目录: " + BridgeService.DiagnosticsRoot);
            sb.AppendLine("捕获标记 capture.active: " + (File.Exists(BridgeService.CaptureMarkerPath) ? "存在（正在抓取）" : "不存在（诊断关闭）"));
            if (File.Exists(BridgeService.BridgeLogPath))
            {
                FileInfo fi = new FileInfo(BridgeService.BridgeLogPath);
                sb.AppendLine("桥接事件日志 bridge-events.jsonl: 存在，" + fi.Length + " 字节，最后更新 " + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            else
            {
                sb.AppendLine("桥接事件日志 bridge-events.jsonl: 不存在（组件尚未写入）");
            }
            sb.AppendLine("诊断包目录: " + BridgeService.CapturesRoot);
            sb.AppendLine("桥接端口 127.0.0.1:" + BridgeService.BridgePort + ": " + (BridgeService.IsPortListening(BridgeService.BridgePort) ? "监听中" : "未监听"));
            sb.AppendLine("已提取的内置抓取工具: " + BridgeService.ToolsDir);
            sb.AppendLine("管理器设置: " + BridgeService.SettingsPath);
            sb.AppendLine("安装记录: " + BridgeService.StatePath);
            txtDiagInfo.Text = sb.ToString();
        }

        private void btnDetect_Click(object sender, EventArgs e)
        {
            if (busy) return;
            Detection d = BridgeService.Detect("", "", "", "");
            txtNcm.Text = d.NcmExe;
            txtFoobar.Text = d.FoobarExe;
            txtProfile.Text = d.FoobarProfileRoot;
            if (string.IsNullOrWhiteSpace(txtBetter.Text)) txtBetter.Text = d.BetterNcmRoot;
            SaveSettingsFromUi();
            UpdateAllStatus();
            if (d.NcmExe.Length == 0 || d.FoobarExe.Length == 0)
                MessageBox.Show(this, "未能自动找到全部播放器，请手动用“浏览…”选择路径。", "自动检测", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private bool EnsureHostsClosed()
        {
            string[] names = BridgeService.RunningHostNames();
            if (names.Length == 0) return true;
            string joined = string.Join(", ", names);
            if (MessageBox.Show(this, "检测到正在运行: " + joined + "\n\n部署或恢复前需要关闭它们（未保存的播放设置请先保存）。\n是否现在关闭？", "关闭播放器", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return false;
            string message;
            bool oldSuppress = suppressLinkClose;
            suppressLinkClose = true;
            bool ok;
            try
            {
                ok = BridgeService.CloseHostProcesses(out message);
            }
            finally
            {
                suppressLinkClose = oldSuppress;
            }
            if (!ok)
            {
                MessageBox.Show(this, "无法关闭播放器：\n" + message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            Thread.Sleep(600);
            return true;
        }

        private void btnInstall_Click(object sender, EventArgs e)
        {
            if (busy) return;
            Detection d = CurrentDetection();
            if (d.NcmExe.Length == 0 || d.FoobarExe.Length == 0 || d.FoobarProfileRoot.Length == 0 || d.BetterNcmRoot.Length == 0)
            {
                MessageBox.Show(this, "请先确认网易云音乐、foobar2000 路径和配置目录都已正确填写。", "路径不完整", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string describe = BridgeService.DescribeDeployment(d);
            if (MessageBox.Show(this, describe + "\n已有文件会先备份。\n\n要部署桥接吗？", "确认部署桥接", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            if (!EnsureHostsClosed()) return;

            bool ok = false;
            string report = "";
            busy = true;
            Cursor = Cursors.WaitCursor;
            try
            {
                BridgeService.SetBridgeEnabled(true);
                report = BridgeService.Deploy(d);
                ok = true;
            }
            catch (Exception ex)
            {
                report = ex.Message;
            }
            finally
            {
                busy = false;
                Cursor = Cursors.Default;
            }
            SaveSettingsFromUi();
            UpdateAllStatus();
            if (!ok)
            {
                MessageBox.Show(this, "部署失败：\n" + report + "\n\n请确认两个播放器已关闭，并以管理员身份运行本程序。", "部署失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            DialogResult go = MessageBox.Show(this, "部署完成：\n" + report + "\n请重启（或启动）两个播放器。\n\n现在启动 foobar2000 和网易云音乐吗？", "部署完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (go == DialogResult.Yes)
            {
                LaunchExe(d.FoobarExe);
                LaunchExe(d.NcmExe);
            }
            UpdateAllStatus();
        }

        private void btnRestore_Click(object sender, EventArgs e)
        {
            if (busy) return;
            if (MessageBox.Show(this, "将按安装记录移除已部署文件（安装前存在的会恢复备份）。\n安装后被修改的文件会保留。是否继续？", "卸载桥接", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            if (!EnsureHostsClosed()) return;
            busy = true;
            Cursor = Cursors.WaitCursor;
            string report = "";
            try { report = BridgeService.Restore(); }
            catch (Exception ex) { report = "失败: " + ex.Message; }
            finally { busy = false; Cursor = Cursors.Default; }
            int liveUnmuted;
            int regCleared;
            AudioSessions.RepairCloudMusicAudio(out liveUnmuted, out regCleared);
            MessageBox.Show(this, report, "卸载结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
            UpdateAllStatus();
        }

        private void btnRefresh_Click(object sender, EventArgs e)
        {
            SaveSettingsFromUi();
            UpdateAllStatus();
        }

        private void LaunchExe(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    MessageBox.Show(this, "找不到可执行文件：\n" + path, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = path;
                psi.WorkingDirectory = Path.GetDirectoryName(path);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "启动失败：" + ex.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnLaunchNcm_Click(object sender, EventArgs e)
        {
            Detection d = CurrentDetection();
            if (d.NcmExe.Length == 0) { MessageBox.Show(this, "未找到网易云音乐路径。", "启动网易云音乐", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            LaunchExe(d.NcmExe);
        }

        private void btnLaunchFoobar_Click(object sender, EventArgs e)
        {
            Detection d = CurrentDetection();
            if (d.FoobarExe.Length == 0) { MessageBox.Show(this, "未找到 foobar2000 路径。", "启动 foobar2000", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            LaunchExe(d.FoobarExe);
        }

        private void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开目录：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnOpenProfile_Click(object sender, EventArgs e)
        {
            Detection d = CurrentDetection();
            string dir = d.ComponentDir.Length > 0 ? d.ComponentDir : d.FoobarProfileRoot;
            if (string.IsNullOrEmpty(dir)) { MessageBox.Show(this, "未确定 foobar2000 配置目录。", "打开目录", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            OpenFolder(dir);
        }

        private void btnOpenBetter_Click(object sender, EventArgs e)
        {
            Detection d = CurrentDetection();
            if (string.IsNullOrEmpty(d.BetterNcmRoot)) { MessageBox.Show(this, "未确定 BetterNCM 数据目录。", "打开目录", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            OpenFolder(d.BetterNcmRoot);
        }

        private void StartCaptureAction(string action)
        {
            try
            {
                BridgeService.EnsureToolsExtracted();
                string script = Path.Combine(BridgeService.ToolsDir, "capture-audio-dropout.ps1");
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -Action " + action;
                psi.UseShellExecute = true;
                Process.Start(psi);
                if (action == "Capture")
                    MessageBox.Show(this, "已打开断音捕获窗口。\n保持窗口运行；听到断音后立刻在该窗口按 Enter 生成诊断包。", "断音捕获", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "启动捕获脚本失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnStartCapture_Click(object sender, EventArgs e) { StartCaptureAction("Capture"); }
        private void btnStopCapture_Click(object sender, EventArgs e) { StartCaptureAction("Stop"); }

        private void btnOpenCaptures_Click(object sender, EventArgs e) { OpenFolder(BridgeService.CapturesRoot); }
        private void btnOpenDiagRoot_Click(object sender, EventArgs e) { OpenFolder(BridgeService.DiagnosticsRoot); }

        private void btnOpenBridgeLog_Click(object sender, EventArgs e)
        {
            string log = BridgeService.BridgeLogPath;
            if (!File.Exists(log))
            {
                MessageBox.Show(this, "还没有桥接事件日志：\n" + log + "\n\n只有诊断捕获开启时，组件才会写入该文件。", "桥接日志", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try { Process.Start("notepad.exe", "\"" + log + "\""); }
            catch (Exception ex) { MessageBox.Show(this, "无法打开日志：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private static string HelpText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("NCM → Foobar 音频桥接控制台（项目版本 " + AppVersion + "）");
            sb.AppendLine();
            sb.AppendLine("一、这个程序做什么");
            sb.AppendLine("  把网易云音乐 Windows 客户端继续当作操作界面，把真正的音频解码和输出交给 foobar2000。");
            sb.AppendLine("  本管理器是图形化的安装、热启停、音量控制与诊断工具，内部已打包：");
            sb.AppendLine("    - BetterNCM 1.3.4 加载器 (BetterNCMII.dll)");
            sb.AppendLine("    - FiosLivetube-NCMtoFB " + AppVersion + " BetterNCM 插件");
            sb.AppendLine("    - foo_ncm_pcm_bridge " + AppVersion + " foobar2000 组件");
            sb.AppendLine("  所有内置文件在构建时都用固定 SHA-256 校验过。");
            sb.AppendLine();
            sb.AppendLine("二、使用步骤");
            sb.AppendLine("  1. 在“设置”页确认两个播放器路径正确（可点“自动检测并填充”或手动浏览）。");
            sb.AppendLine("  2. 首次在“控制台”点击“安装并启用桥接”。之后文件会常驻保留，无需重复安装或卸载。");
            sb.AppendLine("  3. 在控制台点击“停用桥接 / 启用桥接”可秒级切换，无需重启网易云或 foobar2000。");
            sb.AppendLine("  4. 默认打开本管理器时自动启用桥接，关闭本管理器时自动停用桥接并恢复网易云原声（可在“设置”页调整）。");
            sb.AppendLine("  5. 控制台旋钮支持跨独占模式/ASIO 直接调节 foobar2000 内部 dB 音量并实时估算当前听音分贝。");
            sb.AppendLine("  6. 在“设置”页可勾选关闭管理器时同时结束播放器，或开启“播放器联动关闭”。");
            sb.AppendLine();
            sb.AppendLine("三、兼容性说明");
            sb.AppendLine("  - 默认允许所有网易云音乐与 foobar2000 版本直接桥接，不再弹窗拦截版本检查。");
            sb.AppendLine("  - 超清母带（jymaster）本地增强仅支持 3.1.38.205386 的 DLL/模型，其它版本会自动无损回退普通解码。");
            sb.AppendLine("  - 如果 foobar2000 使用 WASAPI Exclusive 或 ASIO 独占声卡，请在网易云音乐设置里选择另一张输出设备。");
            sb.AppendLine("  - 本项目不支持解灰和超过 2 声道的解码。");
            sb.AppendLine();
            sb.AppendLine("四、部署位置");
            sb.AppendLine("  BetterNCM 加载器 -> <网易云目录>\\msimg32.dll");
            sb.AppendLine("  插件包          -> <BetterNCM 数据目录>\\plugins\\NCMFoobarPCMBridge.plugin");
            sb.AppendLine("  插件运行文件    -> <BetterNCM 数据目录>\\plugins_runtime\\NCMFoobarPCMBridge\\");
            sb.AppendLine("  foobar 组件     -> <foobar 配置目录>\\user-components-x64\\foo_ncm_pcm_bridge\\foo_ncm_pcm_bridge.dll");
            sb.AppendLine("  BetterNCM 数据目录默认 C:\\betterncm（与项目安装器一致），可在界面修改。");
            sb.AppendLine();
            sb.AppendLine("五、彻底卸载");
            sb.AppendLine("  平时无需卸载，点控制台“停用桥接”即可恢复网易云原声；");
            sb.AppendLine("  如需彻底移除文件，可在“设置”页底部点击“彻底卸载桥接（删除文件）”（会恢复原有备份）。");
            sb.AppendLine();
            sb.AppendLine("六、诊断");
            sb.AppendLine("  “诊断”页可启动项目自带的 WPR 断音抓取器并打开诊断包目录；抓取器默认关闭。");
            sb.AppendLine("  诊断不会保存 PCM 音频、歌曲内容或带签名的资源 URL。");
            return sb.ToString();
        }
    }
}
