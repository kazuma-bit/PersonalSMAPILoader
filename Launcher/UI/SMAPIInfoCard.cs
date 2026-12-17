using Android.Content;
using Android.Views;
using Android.Widget;
using System;
using Xamarin.Essentials;

namespace Launcher.UI;

public class SMAPIInfoCard : InfoCard
{
    const string NexusUrl = "https://www.nexusmods.com/stardewvalley/mods/44436";

    readonly TextView _currentVersion;
    readonly TextView _gitLatestVersion;
    readonly TextView _buildCode;
    readonly TextView _buildDate;
    readonly TextView _status;
    readonly TextView _newVersionBadge;
    readonly Button _installButton;
    readonly Button _uninstallButton;
    readonly Button _updateButton;
    UpdateState _updateState;
    int _checkGeneration;

    public SMAPIInfoCard(Context context) : base(context)
    {
        _status = AddHeader("SMAPI");
        _newVersionBadge = AddNewVersionBadge(_status);

        AddDivider();

        _currentVersion = AddRow("Installed Version");
        _gitLatestVersion = AddRow("Download Latest Version");
        _buildCode = AddRow("Build Code");
        _buildDate = AddRow("Build Date");

        // ปุ่มอาจยาวขึ้นตามภาษา (เช่น ญี่ปุ่น): ใช้ ActionFlowRow ให้ตัดบรรทัดเองแทน LinearLayout
        var actions = new ActionFlowRow(Context) { CenterChildren = true };
        actions.SetPadding(0, UI.Dp(Context, 8), 0, 0);

        _uninstallButton = CreateActionButton(L10nTool.T("Uninstall"), OnClickUninstall, primary: false);
        actions.AddView(_uninstallButton, ActionParams());

        _installButton = CreateActionButton(L10nTool.T("Install"), OnClickInstall, primary: true);
        actions.AddView(_installButton, ActionParams());

        _updateButton = CreateActionButton(L10nTool.T("Check Update"), OnClickCheckUpdate, primary: false);
        actions.AddView(_updateButton, ActionParams());

        Content.AddView(actions, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        Refresh();
    }

    ViewGroup.LayoutParams ActionParams()
    {
        return new ViewGroup.MarginLayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UI.Dp(Context, 8),
            RightMargin = UI.Dp(Context, 8)
        };
    }

    public void Refresh()
    {
        var installed = SMAPIInstaller.IsInstalled;
        var buildCode = SMAPIInstaller.GetBuildCode();

        _currentVersion.Text = SMAPIInstaller.GetCurrentVersionDisplay();
        _gitLatestVersion.Text = "-";
        _buildCode.Text = buildCode.ToString();
        _buildDate.Text = FormatUnixBuildDate(buildCode);
        SetStatus(_status, installed, L10nTool.T("Installed"), L10nTool.T("Missing"));

        _installButton.Text = installed ? L10nTool.T("Reinstall") : L10nTool.T("Install");
        _uninstallButton.Enabled = installed;
        _uninstallButton.Alpha = installed ? 1f : 0.4f;

        // ข้อมูล release เก่าอาจไม่ตรงกับเวอร์ชันที่เพิ่งติดตั้ง ให้เช็คใหม่ก่อนเสมอ
        _checkGeneration++;
        SetUpdateState(UpdateState.Idle);
        UpdateCheckVisibility();
        if (Connectivity.NetworkAccess == NetworkAccess.Internet)
            OnClickCheckUpdate(null, null);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        // ไม่ใช้ Connectivity.ConnectivityChanged: Essentials 1.7.7 ลงทะเบียน receiver
        // แบบไม่มี flags แล้ว Android 14+ (targetSdk 34+) โยน SecurityException ตอน start
        UpdateCheckVisibility();
    }

    protected override void OnDetachedFromWindow()
    {
        _checkGeneration++;
        if (SMAPIInstaller.OnInstalledSMAPI == Refresh)
            SMAPIInstaller.OnInstalledSMAPI = null;
        base.OnDetachedFromWindow();
    }

    /// <summary>ไม่มีเน็ต (wifi/mobile ปิด) = ไม่ต้องแสดงปุ่ม Check Update</summary>
    void UpdateCheckVisibility()
    {
        bool online = Connectivity.NetworkAccess == NetworkAccess.Internet;
        _updateButton.Visibility = online ? ViewStates.Visible : ViewStates.Gone;

        if (!online)
        {
            _checkGeneration++;
            _gitLatestVersion.Text = "-";
            SetUpdateState(UpdateState.Idle);
        }
    }

    async void OnClickCheckUpdate(object sender, EventArgs e)
    {
        if (_updateState == UpdateState.CanUpdate)
        {
            OpenExternalUrl(NexusUrl);
            return;
        }

        if (_updateState != UpdateState.Idle)
            return;

        int generation = ++_checkGeneration;
        SetUpdateState(UpdateState.Checking);
        try
        {
            var latestVersion = await SMAPIInstaller.AsyncGetGitLatestVersion();
            if (generation != _checkGeneration || !IsAttachedToWindow)
                return;

            if (latestVersion == null)
            {
                SetUpdateState(UpdateState.Idle);
                return;
            }
            _gitLatestVersion.Text = latestVersion.ToString();
            SetUpdateState(latestVersion > SMAPIInstaller.GetCurrentVersion()
                ? UpdateState.CanUpdate
                : UpdateState.Latest);
        }
        catch (Exception ex)
        {
            Console.WriteLine("Check SMAPI update failed: " + ex);
            if (generation != _checkGeneration || !IsAttachedToWindow)
                return;

            SetUpdateState(UpdateState.Idle);
            Toast.MakeText(Context, "Failed to check update", ToastLength.Short)?.Show();
        }
    }

    void SetUpdateState(UpdateState state)
    {
        _updateState = state;
        ApplyUpdateButtonState(_updateButton, _newVersionBadge, state);
    }

    void OnClickUninstall(object sender, EventArgs e)
    {
        SMAPIInstaller.UninstallSMAPI();
        Refresh();
    }

    void OnClickInstall(object sender, EventArgs e)
    {
        SMAPIInstaller.OnInstalledSMAPI = Refresh;
        SMAPIInstaller.OnClickInstallSMAPIZip(sender, e);
    }
}
