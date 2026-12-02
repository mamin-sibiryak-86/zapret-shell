/* 2>nul
@echo off
taskkill /F /IM Zapret.exe >nul 2>&1
taskkill /F /IM ZapretLauncher.exe >nul 2>&1

set "MANIFEST=%~dp0zapret_app.manifest"
> "%MANIFEST%" echo ^<?xml version="1.0" encoding="utf-8"?^>
>>"%MANIFEST%" echo ^<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1"^>
>>"%MANIFEST%" echo   ^<trustInfo xmlns="urn:schemas-microsoft-com:asm.v2"^>
>>"%MANIFEST%" echo     ^<security^>
>>"%MANIFEST%" echo       ^<requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3"^>
>>"%MANIFEST%" echo         ^<requestedExecutionLevel level="requireAdministrator" uiAccess="false" /^>
>>"%MANIFEST%" echo       ^</requestedPrivileges^>
>>"%MANIFEST%" echo     ^</security^>
>>"%MANIFEST%" echo   ^</trustInfo^>
>>"%MANIFEST%" echo ^</assembly^>

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

set "ICON_ARG="
if exist "%~dp0Zapret.ico" set "ICON_ARG=/win32icon:"%~dp0Zapret.ico""

"%CSC%" /nologo /target:winexe %ICON_ARG% /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~f0" >nul 2>&1

if not exist "%~dp0Zapret.exe" if exist "%~dp0Zapret.ico" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "try { Add-Type -AssemblyName System.Drawing; $src = [System.Drawing.Bitmap]::FromFile('%~dp0Zapret.ico'); $bmp = New-Object System.Drawing.Bitmap($src, 256, 256); $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $png = $ms.ToArray(); $src.Dispose(); $bmp.Dispose(); $fs = [System.IO.File]::Create('%~dp0Zapret_fixed.ico'); $bw = New-Object System.IO.BinaryWriter($fs); $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]1); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$png.Length); $bw.Write([uint32]22); $bw.Write($png); $bw.Close(); $fs.Close() } catch {}"
    if exist "%~dp0Zapret_fixed.ico" (
        move /y "%~dp0Zapret_fixed.ico" "%~dp0Zapret.ico" >nul 2>&1
        "%CSC%" /nologo /target:winexe /win32icon:"%~dp0Zapret.ico" /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~f0"
    ) else (
        "%CSC%" /nologo /target:winexe /win32manifest:"%MANIFEST%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:"%~dp0Zapret.exe" "%~f0"
    )
)

del /q "%MANIFEST%" >nul 2>&1
ie4uinit.exe -show >nul 2>&1

if exist "%~dp0Zapret.exe" (
    start "" "%~dp0Zapret.exe"
) else (
    pause
)
exit /b
*/

using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

public class ThemeButton : Button
{
    public Color NormalBack;
    public Color HoverBack;
    public Color DisabledBack;
    public Color NormalFore;
    public Color DisabledFore;
    public Color BorderCol;
    public Color ArrowCol;
    public bool IsDropdown;
    private bool isHovered = false;

    public ThemeButton()
    {
        this.SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        this.FlatStyle = FlatStyle.Flat;
        this.Cursor = Cursors.Hand;
        ArrowCol = Color.FromArgb(140, 140, 155);
        IsDropdown = false;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        if (!isHovered) { isHovered = true; this.Invalidate(); }
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (isHovered) { isHovered = false; this.Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color bg = !this.Enabled ? DisabledBack : (isHovered ? HoverBack : NormalBack);
        Color fg = !this.Enabled ? DisabledFore : NormalFore;

        using (SolidBrush b = new SolidBrush(bg))
        {
            g.FillRectangle(b, this.ClientRectangle);
        }

        if (BorderCol != Color.Empty)
        {
            using (Pen p = new Pen(BorderCol, 1))
            {
                g.DrawRectangle(p, 0, 0, this.Width - 1, this.Height - 1);
            }
        }

        if (IsDropdown)
        {
            Rectangle textRect = new Rectangle(10, 0, this.Width - 34, this.Height);
            TextRenderer.DrawText(
                g,
                this.Text,
                this.Font,
                textRect,
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            );
            Rectangle arrowRect = new Rectangle(this.Width - 26, 0, 20, this.Height);
            TextRenderer.DrawText(
                g,
                "\u25BE",
                this.Font,
                arrowRect,
                ArrowCol,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            );
        }
        else
        {
            TextRenderer.DrawText(
                g,
                this.Text,
                this.Font,
                this.ClientRectangle,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            );
        }
    }
}

public class SystemMenuColorTable : ProfessionalColorTable
{
    private bool dark;
    public SystemMenuColorTable(bool isDark) { dark = isDark; }

    public override Color ToolStripDropDownBackground { get { return dark ? Color.FromArgb(28, 28, 34) : Color.FromArgb(255, 255, 255); } }
    public override Color MenuBorder { get { return dark ? Color.FromArgb(56, 56, 68) : Color.FromArgb(210, 210, 218); } }
    public override Color MenuItemBorder { get { return dark ? Color.FromArgb(72, 72, 88) : Color.FromArgb(195, 195, 205); } }
    public override Color MenuItemSelected { get { return dark ? Color.FromArgb(44, 44, 54) : Color.FromArgb(238, 238, 244); } }
    public override Color MenuItemSelectedGradientBegin { get { return MenuItemSelected; } }
    public override Color MenuItemSelectedGradientEnd { get { return MenuItemSelected; } }
    public override Color SeparatorDark { get { return dark ? Color.FromArgb(48, 48, 58) : Color.FromArgb(225, 225, 232); } }
    public override Color SeparatorLight { get { return SeparatorDark; } }
}

public class SystemMenuRenderer : ToolStripProfessionalRenderer
{
    private bool dark;
    public SystemMenuRenderer(bool isDark) : base(new SystemMenuColorTable(isDark)) { dark = isDark; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (dark)
            e.TextColor = e.Item.Enabled ? Color.FromArgb(240, 240, 245) : Color.FromArgb(120, 120, 135);
        else
            e.TextColor = e.Item.Enabled ? Color.FromArgb(24, 24, 28) : Color.FromArgb(140, 140, 150);
        base.OnRenderItemText(e);
    }
}

public class ZapretApp : Form
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private Panel headerCard;
    private Panel folderBox;
    private Label lblTitle;
    private Label lblStatusBadge;
    private Label lblSubStatus;
    private Label lblFolderCap;
    private Label lblBatCap;
    private ThemeButton btnBrowse;
    private ThemeButton btnSelectBat;
    private ContextMenuStrip batMenu;
    private ThemeButton btnStart;
    private ThemeButton btnStop;
    private ToolTip pathToolTip;

    private NotifyIcon trayIcon;
    private ContextMenuStrip trayMenu;
    private ToolStripMenuItem trayStatusItem;
    private ToolStripMenuItem trayToggleItem;
    private System.Windows.Forms.Timer statusTimer;

    private Icon appMainIcon;
    private Icon iconRunning;
    private Icon iconStopped;

    private string configPath;
    private string legacyConfigPath;
    private string selectedFolder = "";
    private string selectedBat = "";
    private int spawnedPid = 0;
    private float dpiScale = 1.0f;

    private bool isDarkTheme = true;
    private Color borderColor = Color.FromArgb(48, 48, 58);
    private Color folderTextColor = Color.FromArgb(215, 215, 225);

    private int lastRunningState = -1;
    private string lastBatName = null;
    private bool allowVisible = true;

    private EventWaitHandle restoreEvent;
    private RegisteredWaitHandle registeredWait;

    private int S(int val)
    {
        return (int)Math.Round(val * dpiScale);
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!allowVisible)
        {
            value = false;
            if (!this.IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    public ZapretApp(EventWaitHandle evt, bool startInTray, bool autoStartBat)
    {
        restoreEvent = evt;
        allowVisible = !startInTray;

        using (Graphics g = this.CreateGraphics())
        {
            dpiScale = g.DpiX / 96.0f;
        }

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        configPath = Path.Combine(baseDir, "zapret.cfg");
        legacyConfigPath = Path.Combine(baseDir, "zapret_launcher.cfg");

        iconRunning = CreateModernIcon(Color.FromArgb(34, 197, 94));
        iconStopped = CreateModernIcon(Color.FromArgb(113, 113, 122));

        try
        {
            appMainIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch {}
        if (appMainIcon == null) appMainIcon = iconStopped;

        this.Text = "Zapret";
        this.ClientSize = new Size(S(420), S(274));
        this.StartPosition = FormStartPosition.CenterScreen;
        this.FormBorderStyle = FormBorderStyle.FixedSingle;
        this.MaximizeBox = false;
        this.Font = new Font("Segoe UI", 9.2f, FontStyle.Regular);
        this.Icon = appMainIcon;

        pathToolTip = new ToolTip();
        pathToolTip.InitialDelay = 250;
        pathToolTip.ReshowDelay = 100;
        pathToolTip.AutoPopDelay = 10000;
        pathToolTip.ShowAlways = true;

        int pad = S(16);
        int fullW = S(388);

        // --- ВЕРХНЯЯ КАРТОЧКА СТАТУСА ---
        headerCard = new Panel();
        headerCard.Location = new Point(pad, S(14));
        headerCard.Size = new Size(fullW, S(58));
        headerCard.Paint += delegate(object s, PaintEventArgs e) {
            using (Pen p = new Pen(borderColor, 1))
                e.Graphics.DrawRectangle(p, 0, 0, headerCard.Width - 1, headerCard.Height - 1);
        };
        this.Controls.Add(headerCard);

        lblTitle = new Label();
        lblTitle.Text = "Zapret";
        lblTitle.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        lblTitle.Location = new Point(S(14), S(8));
        lblTitle.AutoSize = true;
        headerCard.Controls.Add(lblTitle);

        lblSubStatus = new Label();
        lblSubStatus.Text = "\u041F\u0440\u043E\u0446\u0435\u0441\u0441 \u043D\u0435 \u0437\u0430\u043F\u0443\u0449\u0435\u043D";
        lblSubStatus.Font = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        lblSubStatus.Location = new Point(S(15), S(32));
        lblSubStatus.Size = new Size(S(230), S(18));
        lblSubStatus.AutoEllipsis = true;
        headerCard.Controls.Add(lblSubStatus);

        lblStatusBadge = new Label();
        lblStatusBadge.Text = "\u25CF  \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u043B\u0435\u043D";
        lblStatusBadge.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        lblStatusBadge.TextAlign = ContentAlignment.MiddleRight;
        lblStatusBadge.Location = new Point(S(240), S(18));
        lblStatusBadge.Size = new Size(S(134), S(22));
        headerCard.Controls.Add(lblStatusBadge);

        // --- 1. ВЫБОР ПАПКИ ---
        lblFolderCap = new Label();
        lblFolderCap.Text = "\u041F\u0410\u041F\u041A\u0410 \u0421 \u0424\u0410\u0419\u041B\u0410\u041C\u0418";
        lblFolderCap.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        lblFolderCap.Location = new Point(pad, S(86));
        lblFolderCap.AutoSize = true;
        this.Controls.Add(lblFolderCap);

        folderBox = new Panel();
        folderBox.Location = new Point(pad, S(105));
        folderBox.Size = new Size(S(296), S(34));
        folderBox.Paint += delegate(object s, PaintEventArgs e) {
            using (Pen p = new Pen(borderColor, 1))
                e.Graphics.DrawRectangle(p, 0, 0, folderBox.Width - 1, folderBox.Height - 1);

            string display = string.IsNullOrEmpty(selectedFolder) ? "\u041D\u0435 \u0432\u044B\u0431\u0440\u0430\u043D\u0430" : selectedFolder;
            Rectangle textRect = new Rectangle(S(10), 0, folderBox.Width - S(20), folderBox.Height);
            TextRenderer.DrawText(
                e.Graphics,
                display,
                this.Font,
                textRect,
                folderTextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            );
        };
        this.Controls.Add(folderBox);

        btnBrowse = new ThemeButton();
        btnBrowse.Text = "\u041E\u0431\u0437\u043E\u0440";
        btnBrowse.Location = new Point(pad + S(304), S(105));
        btnBrowse.Size = new Size(S(84), S(34));
        btnBrowse.Click += OnBrowseClick;
        this.Controls.Add(btnBrowse);

        // --- 2. СКРИПТ (BAT-ФАЙЛ) ---
        lblBatCap = new Label();
        lblBatCap.Text = "\u0421\u041A\u0420\u0418\u041F\u0422 (BAT-\u0424\u0410\u0419\u041B)";
        lblBatCap.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        lblBatCap.Location = new Point(pad, S(151));
        lblBatCap.AutoSize = true;
        this.Controls.Add(lblBatCap);

        batMenu = new ContextMenuStrip();
        batMenu.ShowImageMargin = false;
        batMenu.Font = new Font("Segoe UI", 9.2f);

        btnSelectBat = new ThemeButton();
        btnSelectBat.Text = "\u0412\u044B\u0431\u0435\u0440\u0438\u0442\u0435 \u0444\u0430\u0439\u043B...";
        btnSelectBat.IsDropdown = true;
        btnSelectBat.Location = new Point(pad, S(170));
        btnSelectBat.Size = new Size(fullW, S(34));
        btnSelectBat.Click += OnSelectBatClick;
        this.Controls.Add(btnSelectBat);

        // --- 3. КНОПКИ ЗАПУСТИТЬ / ОСТАНОВИТЬ ---
        int halfW = S(189);
        btnStart = new ThemeButton();
        btnStart.Text = "\u25B6  \u0417\u0430\u043F\u0443\u0441\u0442\u0438\u0442\u044C";
        btnStart.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        btnStart.Location = new Point(pad, S(218));
        btnStart.Size = new Size(halfW, S(40));
        btnStart.NormalBack = Color.FromArgb(22, 163, 74);
        btnStart.HoverBack = Color.FromArgb(21, 128, 61);
        btnStart.NormalFore = Color.White;
        btnStart.BorderCol = Color.Empty;
        btnStart.Click += delegate { StartZapret(false); };
        this.Controls.Add(btnStart);

        btnStop = new ThemeButton();
        btnStop.Text = "\u25A0  \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u0438\u0442\u044C";
        btnStop.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        btnStop.Location = new Point(pad + fullW - halfW, S(218));
        btnStop.Size = new Size(halfW, S(40));
        btnStop.NormalBack = Color.FromArgb(220, 38, 38);
        btnStop.HoverBack = Color.FromArgb(185, 28, 28);
        btnStop.NormalFore = Color.White;
        btnStop.BorderCol = Color.Empty;
        btnStop.Click += delegate { StopZapret(); };
        this.Controls.Add(btnStop);

        // --- 4. СИСТЕМНЫЙ ТРЕЙ ---
        trayMenu = new ContextMenuStrip();
        trayMenu.ShowImageMargin = false;
        trayMenu.Font = new Font("Segoe UI", 9f);

        trayStatusItem = new ToolStripMenuItem("Zapret: \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u043B\u0435\u043D");
        trayStatusItem.Enabled = false;
        trayMenu.Items.Add(trayStatusItem);
        trayMenu.Items.Add(new ToolStripSeparator());

        trayToggleItem = new ToolStripMenuItem("\u25B6  \u0417\u0430\u043F\u0443\u0441\u0442\u0438\u0442\u044C");
        trayToggleItem.Click += delegate {
            if (IsZapretRunning()) StopZapret();
            else StartZapret(false);
        };
        trayMenu.Items.Add(trayToggleItem);

        ToolStripMenuItem trayOpenItem = new ToolStripMenuItem("\u041E\u0442\u043A\u0440\u044B\u0442\u044C Zapret");
        trayOpenItem.Click += delegate { RestoreFromTray(); };
        trayMenu.Items.Add(trayOpenItem);

        trayMenu.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem trayExitItem = new ToolStripMenuItem("\u0412\u044B\u0445\u043E\u0434 (\u043E\u0441\u0442\u0430\u043D\u043E\u0432\u0438\u0442\u044C \u043F\u0440\u043E\u0446\u0435\u0441\u0441)");
        trayExitItem.Click += delegate {
            StopZapret();
            trayIcon.Visible = false;
            Application.Exit();
        };
        trayMenu.Items.Add(trayExitItem);

        trayIcon = new NotifyIcon();
        trayIcon.Icon = iconStopped;
        trayIcon.Text = "Zapret \u2014 \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u043B\u0435\u043D";
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.Visible = true;
        trayIcon.MouseClick += delegate(object s, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left)
            {
                if (this.Visible && this.WindowState != FormWindowState.Minimized)
                    this.Hide();
                else
                    RestoreFromTray();
            }
        };

        this.Resize += delegate {
            if (this.WindowState == FormWindowState.Minimized)
                this.Hide();
        };

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        this.FormClosing += delegate {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (registeredWait != null) registeredWait.Unregister(null);
            statusTimer.Stop();
            StopZapret();
            trayIcon.Visible = false;
        };

        if (!this.IsHandleCreated) CreateHandle();

        if (restoreEvent != null)
        {
            registeredWait = ThreadPool.RegisterWaitForSingleObject(
                restoreEvent,
                delegate {
                    try
                    {
                        if (this.IsHandleCreated && !this.IsDisposed)
                        {
                            this.BeginInvoke((MethodInvoker)delegate { RestoreFromTray(); });
                        }
                    }
                    catch {}
                },
                null,
                -1,
                false
            );
        }

        LoadConfig();
        ApplySystemTheme();

        if (autoStartBat)
        {
            StartZapret(true);
        }

        UpdateStatusUI(true);

        statusTimer = new System.Windows.Forms.Timer();
        statusTimer.Interval = 2000;
        statusTimer.Tick += delegate { UpdateStatusUI(false); };
        statusTimer.Start();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color || e.Category == UserPreferenceCategory.VisualStyle)
        {
            ApplySystemTheme();
        }
    }

    private bool DetectWindowsDarkMode()
    {
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key != null)
                {
                    object val = key.GetValue("AppsUseLightTheme");
                    if (val != null)
                        return Convert.ToInt32(val) == 0;
                }
            }
        }
        catch {}
        return true;
    }

    private void ApplySystemTheme()
    {
        isDarkTheme = DetectWindowsDarkMode();

        try
        {
            int darkAttr = isDarkTheme ? 1 : 0;
            DwmSetWindowAttribute(this.Handle, 20, ref darkAttr, sizeof(int));
            DwmSetWindowAttribute(this.Handle, 19, ref darkAttr, sizeof(int));
        }
        catch {}

        if (isDarkTheme)
        {
            this.BackColor = Color.FromArgb(18, 18, 22);
            this.ForeColor = Color.FromArgb(240, 240, 245);
            headerCard.BackColor = Color.FromArgb(26, 26, 32);
            folderBox.BackColor = Color.FromArgb(26, 26, 32);
            borderColor = Color.FromArgb(46, 46, 58);
            folderTextColor = Color.FromArgb(220, 220, 230);

            lblTitle.ForeColor = Color.FromArgb(248, 248, 252);
            lblSubStatus.ForeColor = Color.FromArgb(145, 145, 160);
            lblFolderCap.ForeColor = Color.FromArgb(135, 135, 150);
            lblBatCap.ForeColor = Color.FromArgb(135, 135, 150);

            btnBrowse.NormalBack = Color.FromArgb(28, 28, 36);
            btnBrowse.HoverBack = Color.FromArgb(38, 38, 48);
            btnBrowse.NormalFore = Color.FromArgb(240, 240, 245);
            btnBrowse.BorderCol = Color.FromArgb(48, 48, 60);

            btnSelectBat.NormalBack = Color.FromArgb(28, 28, 36);
            btnSelectBat.HoverBack = Color.FromArgb(38, 38, 48);
            btnSelectBat.NormalFore = Color.FromArgb(240, 240, 245);
            btnSelectBat.BorderCol = Color.FromArgb(48, 48, 60);
            btnSelectBat.ArrowCol = Color.FromArgb(150, 150, 165);

            btnStart.DisabledBack = Color.FromArgb(24, 28, 26);
            btnStart.DisabledFore = Color.FromArgb(90, 100, 95);
            btnStop.DisabledBack = Color.FromArgb(28, 24, 26);
            btnStop.DisabledFore = Color.FromArgb(100, 90, 95);
        }
        else
        {
            this.BackColor = Color.FromArgb(243, 243, 246);
            this.ForeColor = Color.FromArgb(24, 24, 28);
            headerCard.BackColor = Color.FromArgb(255, 255, 255);
            folderBox.BackColor = Color.FromArgb(255, 255, 255);
            borderColor = Color.FromArgb(214, 214, 222);
            folderTextColor = Color.FromArgb(35, 35, 45);

            lblTitle.ForeColor = Color.FromArgb(20, 20, 26);
            lblSubStatus.ForeColor = Color.FromArgb(105, 105, 120);
            lblFolderCap.ForeColor = Color.FromArgb(100, 100, 115);
            lblBatCap.ForeColor = Color.FromArgb(100, 100, 115);

            btnBrowse.NormalBack = Color.FromArgb(255, 255, 255);
            btnBrowse.HoverBack = Color.FromArgb(236, 236, 242);
            btnBrowse.NormalFore = Color.FromArgb(24, 24, 28);
            btnBrowse.BorderCol = Color.FromArgb(205, 205, 215);

            btnSelectBat.NormalBack = Color.FromArgb(255, 255, 255);
            btnSelectBat.HoverBack = Color.FromArgb(236, 236, 242);
            btnSelectBat.NormalFore = Color.FromArgb(24, 24, 28);
            btnSelectBat.BorderCol = Color.FromArgb(205, 205, 215);
            btnSelectBat.ArrowCol = Color.FromArgb(100, 100, 115);

            btnStart.DisabledBack = Color.FromArgb(228, 232, 230);
            btnStart.DisabledFore = Color.FromArgb(145, 150, 148);
            btnStop.DisabledBack = Color.FromArgb(232, 228, 230);
            btnStop.DisabledFore = Color.FromArgb(150, 145, 148);
        }

        batMenu.Renderer = new SystemMenuRenderer(isDarkTheme);
        trayMenu.Renderer = new SystemMenuRenderer(isDarkTheme);

        UpdateStatusBadgeColors(lastRunningState == 1);
        headerCard.Invalidate();
        folderBox.Invalidate();
        btnBrowse.Invalidate();
        btnSelectBat.Invalidate();
        btnStart.Invalidate();
        btnStop.Invalidate();
    }

    private void UpdateStatusBadgeColors(bool running)
    {
        if (running)
        {
            lblStatusBadge.ForeColor = isDarkTheme ? Color.FromArgb(74, 222, 128) : Color.FromArgb(22, 163, 74);
        }
        else
        {
            lblStatusBadge.ForeColor = isDarkTheme ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
        }
    }

    private void RestoreFromTray()
    {
        allowVisible = true;
        this.Show();
        if (this.WindowState == FormWindowState.Minimized)
            this.WindowState = FormWindowState.Normal;
        ApplySystemTheme();
        this.Activate();
        SetForegroundWindow(this.Handle);
    }

    private Icon CreateModernIcon(Color accent)
    {
        using (Bitmap bmp = new Bitmap(32, 32))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 24, 30)))
                    g.FillEllipse(bg, 1, 1, 30, 30);
                using (Pen border = new Pen(Color.FromArgb(65, 65, 80), 2f))
                    g.DrawEllipse(border, 2, 2, 28, 28);
                using (SolidBrush core = new SolidBrush(accent))
                    g.FillEllipse(core, 8, 8, 16, 16);
            }
            IntPtr hIcon = bmp.GetHicon();
            Icon cloned = (Icon)Icon.FromHandle(hIcon).Clone();
            DestroyIcon(hIcon);
            return cloned;
        }
    }

    private void UpdatePathTooltip()
    {
        pathToolTip.SetToolTip(folderBox, string.IsNullOrEmpty(selectedFolder) ? "" : selectedFolder);
        pathToolTip.SetToolTip(btnSelectBat, string.IsNullOrEmpty(selectedBat) ? "" : selectedBat);
    }

    private void OnBrowseClick(object sender, EventArgs e)
    {
        using (FolderBrowserDialog fbd = new FolderBrowserDialog())
        {
            if (!string.IsNullOrEmpty(selectedFolder) && Directory.Exists(selectedFolder))
                fbd.SelectedPath = selectedFolder;

            if (fbd.ShowDialog() == DialogResult.OK)
            {
                selectedFolder = fbd.SelectedPath;
                selectedBat = "";
                btnSelectBat.Text = "\u0412\u044B\u0431\u0435\u0440\u0438\u0442\u0435 \u0444\u0430\u0439\u043B...";
                folderBox.Invalidate();
                UpdatePathTooltip();
                PopulateBatMenu();
                SaveConfig();
            }
        }
    }

    private void OnSelectBatClick(object sender, EventArgs e)
    {
        PopulateBatMenu();
        batMenu.MinimumSize = new Size(btnSelectBat.Width, 0);
        batMenu.Show(btnSelectBat, new Point(0, btnSelectBat.Height));
    }

    private void PopulateBatMenu()
    {
        batMenu.Items.Clear();
        if (string.IsNullOrEmpty(selectedFolder) || !Directory.Exists(selectedFolder))
        {
            ToolStripItem noFolder = batMenu.Items.Add("\u0421\u043D\u0430\u0447\u0430\u043B\u0430 \u0432\u044B\u0431\u0435\u0440\u0438\u0442\u0435 \u043F\u0430\u043F\u043A\u0443");
            noFolder.Enabled = false;
            return;
        }

        string[] files = Directory.GetFiles(selectedFolder, "*.bat");
        foreach (string f in files)
        {
            string name = Path.GetFileName(f);
            if (name == "_zapret_bg_runner.bat") continue;
            ToolStripItem item = batMenu.Items.Add(name);
            item.Click += delegate(object s, EventArgs args) {
                ToolStripItem clicked = (ToolStripItem)s;
                selectedBat = clicked.Text;
                btnSelectBat.Text = selectedBat;
                UpdatePathTooltip();
                SaveConfig();
                UpdateStatusUI(true);
            };
        }

        if (batMenu.Items.Count == 0)
        {
            ToolStripItem empty = batMenu.Items.Add("\u041D\u0435\u0442 .bat \u0444\u0430\u0439\u043B\u043E\u0432 \u0432 \u043F\u0430\u043F\u043A\u0435");
            empty.Enabled = false;
        }
    }

    private bool IsZapretRunning()
    {
        bool found = false;
        Process[] winws = Process.GetProcessesByName("winws");
        if (winws.Length > 0)
        {
            found = true;
        }
        foreach (Process p in winws)
        {
            try { p.Dispose(); } catch {}
        }
        if (found) return true;

        if (spawnedPid > 0)
        {
            try
            {
                using (Process p = Process.GetProcessById(spawnedPid))
                {
                    if (!p.HasExited) return true;
                }
            }
            catch { spawnedPid = 0; }
        }
        return false;
    }

    private void StartZapret(bool silent)
    {
        if (string.IsNullOrEmpty(selectedFolder) || string.IsNullOrEmpty(selectedBat))
        {
            if (!silent)
                MessageBox.Show("\u0421\u043D\u0430\u0447\u0430\u043B\u0430 \u0432\u044B\u0431\u0435\u0440\u0438\u0442\u0435 \u043F\u0430\u043F\u043A\u0443 \u0438 BAT-\u0444\u0430\u0439\u043B!", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string batPath = Path.Combine(selectedFolder, selectedBat);
        if (!File.Exists(batPath))
        {
            if (!silent)
                MessageBox.Show("BAT-\u0444\u0430\u0439\u043B \u043D\u0435 \u043D\u0430\u0439\u0434\u0435\u043D!", "Zapret", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        StopZapret();

        string runnerPath = Path.Combine(selectedFolder, "_zapret_bg_runner.bat");
        try
        {
            string content = File.ReadAllText(batPath, Encoding.UTF8);
            content = Regex.Replace(content, @"\s+/min\s+", " /b ", RegexOptions.IgnoreCase);
            File.WriteAllText(runnerPath, content, Encoding.UTF8);
        }
        catch
        {
            runnerPath = batPath;
        }

        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = "cmd.exe";
        psi.Arguments = "/c \"" + runnerPath + "\"";
        psi.WorkingDirectory = selectedFolder;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WindowStyle = ProcessWindowStyle.Hidden;

        Process proc = Process.Start(psi);
        if (proc != null)
        {
            spawnedPid = proc.Id;
            proc.Dispose();
        }

        UpdateStatusUI(true);
    }

    private void StopZapret()
    {
        if (spawnedPid > 0)
        {
            RunHiddenTaskkill("/F /T /PID " + spawnedPid);
            spawnedPid = 0;
        }
        if (IsZapretRunning())
        {
            RunHiddenTaskkill("/F /IM winws.exe /T");
        }
        if (!string.IsNullOrEmpty(selectedFolder))
        {
            string runnerPath = Path.Combine(selectedFolder, "_zapret_bg_runner.bat");
            try { if (File.Exists(runnerPath)) File.Delete(runnerPath); } catch {}
        }
        UpdateStatusUI(true);
    }

    private void RunHiddenTaskkill(string args)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("taskkill.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            using (Process p = Process.Start(psi))
            {
                if (p != null) p.WaitForExit(2000);
            }
        }
        catch {}
    }

    private void UpdateStatusUI(bool force)
    {
        bool running = IsZapretRunning();
        int stateInt = running ? 1 : 0;
        string name = string.IsNullOrEmpty(selectedBat) ? "winws.exe" : selectedBat;

        if (!force && stateInt == lastRunningState && name == lastBatName)
            return;

        lastRunningState = stateInt;
        lastBatName = name;

        UpdateStatusBadgeColors(running);

        if (running)
        {
            lblStatusBadge.Text = "\u25CF  \u0420\u0430\u0431\u043E\u0442\u0430\u0435\u0442";
            lblSubStatus.Text = "\u0410\u043A\u0442\u0438\u0432\u0435\u043D: " + name;
            trayIcon.Icon = iconRunning;
            string tip = "Zapret \u2014 \u0420\u0430\u0431\u043E\u0442\u0430\u0435\u0442 (" + name + ")";
            trayIcon.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            trayStatusItem.Text = "\u25CF  \u0420\u0430\u0431\u043E\u0442\u0430\u0435\u0442: " + name;
            trayToggleItem.Text = "\u25A0  \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u0438\u0442\u044C";
            btnStart.Enabled = false;
            btnStop.Enabled = true;
        }
        else
        {
            lblStatusBadge.Text = "\u25CF  \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u043B\u0435\u043D";
            lblSubStatus.Text = "\u041F\u0440\u043E\u0446\u0435\u0441\u0441 \u043D\u0435 \u0437\u0430\u043F\u0443\u0449\u0435\u043D";
            trayIcon.Icon = iconStopped;
            trayIcon.Text = "Zapret \u2014 \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u043B\u0435\u043D";
            trayStatusItem.Text = "Zapret: \u041E\u0441\u0442\u0430\u043D\u043E\u0432\u043B\u0435\u043D";
            trayToggleItem.Text = "\u25B6  \u0417\u0430\u043F\u0443\u0441\u0442\u0438\u0442\u044C";
            btnStart.Enabled = true;
            btnStop.Enabled = false;
        }

        btnStart.Invalidate();
        btnStop.Invalidate();
    }

    private void SaveConfig()
    {
        try
        {
            File.WriteAllLines(configPath, new string[] { selectedFolder, selectedBat }, Encoding.UTF8);
        }
        catch {}
    }

    private void LoadConfig()
    {
        try
        {
            string pathToRead = File.Exists(configPath) ? configPath : (File.Exists(legacyConfigPath) ? legacyConfigPath : "");
            if (!string.IsNullOrEmpty(pathToRead))
            {
                string[] lines = File.ReadAllLines(pathToRead, Encoding.UTF8);
                if (lines.Length >= 1 && Directory.Exists(lines[0]))
                {
                    selectedFolder = lines[0];
                    PopulateBatMenu();
                }
                if (lines.Length >= 2 && !string.IsNullOrEmpty(lines[1]))
                {
                    string full = Path.Combine(selectedFolder, lines[1]);
                    if (File.Exists(full))
                    {
                        selectedBat = lines[1];
                        btnSelectBat.Text = selectedBat;
                    }
                }
                UpdatePathTooltip();
            }
        }
        catch {}
    }

    [STAThread]
    public static void Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch {}
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool startInTray = false;
        bool autoStartBat = false;
        if (args != null)
        {
            foreach (string arg in args)
            {
                if (string.IsNullOrEmpty(arg)) continue;
                string a = arg.Trim().ToLowerInvariant();
                if (a == "-tray" || a == "/tray" || a == "--tray")
                    startInTray = true;
                else if (a == "-autostart" || a == "/autostart" || a == "--autostart")
                    autoStartBat = true;
            }
        }

        bool isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        if (!isAdmin)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                if (args != null && args.Length > 0)
                    psi.Arguments = string.Join(" ", args);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch {}
            return;
        }

        bool createdNew;
        using (Mutex mutex = new Mutex(true, @"Local\ZapretAppSingleInstanceMutex_v2", out createdNew))
        {
            if (!createdNew)
            {
                try
                {
                    using (EventWaitHandle existingEvt = EventWaitHandle.OpenExisting(@"Local\ZapretAppRestoreEvent_v2"))
                    {
                        existingEvt.Set();
                        return;
                    }
                }
                catch
                {
                    MessageBox.Show(
                        "\u041F\u0440\u0438\u043B\u043E\u0436\u0435\u043D\u0438\u0435 \u0443\u0436\u0435 \u043E\u0442\u043A\u0440\u044B\u0442\u043E!",
                        "Zapret",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                    return;
                }
            }

            using (EventWaitHandle restoreEvt = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ZapretAppRestoreEvent_v2"))
            {
                Application.Run(new ZapretApp(restoreEvt, startInTray, autoStartBat));
            }
        }
    }
}