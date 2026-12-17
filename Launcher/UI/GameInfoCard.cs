using Android.Content;
using Android.Views;
using Android.Widget;
using Octokit;
using System;
using Xamarin.Essentials;

namespace Launcher.UI;

public class GameInfoCard : InfoCard
{
    const string Owner = "NRTnarathip";
    const string Repo = "SMAPI-Android-Launcher";
    const string ReleasesUrl = "https://github.com/" + Owner + "/" + Repo + "/releases/latest";

    readonly TextView _status;
    readonly TextView _newVersionBadge;
    readonly TextView _latestVersion;
    readonly TextView _gameVersion;
    readonly TextView _verify;
    readonly TextView _gamePackage;
    readonly TextView _splitContent;
    readonly TextView _contentApkPath;
    readonly ViewGroup _actions;
    readonly Button _checkButton;
    UpdateState _state;
    int _checkGeneration;

    public GameInfoCard(Context context) : base(context)
    {
        _status = AddHeader("Launcher & Game");
        _newVersionBadge = AddNewVersionBadge(_status);

        AddDivider();

        AddRow("Launcher Version", AppInfo.VersionString);
        AddRow("Launcher Build Code", AppInfo.BuildString);
        AddRow("Launcher Build Date", GetLauncherBuildDateText());
        _latestVersion = AddRow("Launcher Latest Version");
        _gameVersion = AddRow("Game Version");
        AddRow("Minimum Requirements Version", GameApkTool.SupportMinimumGameVersion.ToString());
        _verify = AddRow("Verify");
        AddRow("Personal Build", "kazuma-bit (Googleless Patch: IvanKr08)");
        _gamePackage = AddRow("Game Package");
        _splitContent = AddRow("Split Content");
        _contentApkPath = AddRow("Content Apk Path");

        _actions = new ActionFlowRow(Context) { CenterChildren = true };
        _actions.SetPadding(0, UI.Dp(Context, 8), 0, 0);
        _checkButton = CreateActionButton(L10nTool.T("Check Update"), OnClickCheck, primary: false);
        _actions.AddView(_checkButton, new ViewGroup.MarginLayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UI.Dp(Context, 8)
        });
        Content.AddView(_actions);

        Refresh(checkUpdate: true);
    }

    public void Refresh(bool checkUpdate = false)
    {
        var installed = GameApkTool.IsInstalled;
        SetStatus(_status, installed, L10nTool.T("Installed"), L10nTool.T("Missing"));
        _gameVersion.Text = GameApkTool.CurrentGameVersion.ToString();
        _verify.Text = GetVerifyText(installed);
        _gamePackage.Text = GameApkTool.CurrentPackageInfo?.PackageName ?? "-";
        _splitContent.Text = GameApkTool.IsSplitContent.ToString();
        _contentApkPath.Text = GameApkTool.ContentApkPath ?? "-";

        if (checkUpdate)
        {
            _checkGeneration++;
            SetState(UpdateState.Idle);
        }

        // ไม่มีเน็ต (wifi/mobile ปิด) = ไม่ต้องแสดงปุ่มเลย
        UpdateCheckVisibility();
        if (checkUpdate && Connectivity.NetworkAccess == NetworkAccess.Internet)
            OnClickCheck(null, null);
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
        base.OnDetachedFromWindow();
    }

    void UpdateCheckVisibility()
    {
        bool online = Connectivity.NetworkAccess == NetworkAccess.Internet;
        _actions.Visibility = online ? ViewStates.Visible : ViewStates.Gone;

        if (!online)
        {
            _checkGeneration++;
            _latestVersion.Text = "-";
            SetState(UpdateState.Idle);
        }
    }

    static Version CurrentVersion =>
        Version.TryParse(AppInfo.VersionString, out var version) ? version : new Version(0, 0, 0);

    async void OnClickCheck(object sender, EventArgs e)
    {
        if (_state == UpdateState.CanUpdate)
        {
            OpenExternalUrl(ReleasesUrl);
            return;
        }

        if (_state != UpdateState.Idle)
            return;

        int generation = ++_checkGeneration;
        SetState(UpdateState.Checking);
        try
        {
            var github = new GitHubClient(new ProductHeaderValue("SMAPI-Android-Launcher"));
            var release = await github.Repository.Release.GetLatest(Owner, Repo);
            if (generation != _checkGeneration || !IsAttachedToWindow)
                return;

            var latest = SMAPIInstaller.ParseVersion(release.TagName);
            if (latest == null)
            {
                SetState(UpdateState.Idle);
                Toast.MakeText(Context, "Failed to check update", ToastLength.Short)?.Show();
                return;
            }

            _latestVersion.Text = latest.ToString();
            SetState(latest > CurrentVersion ? UpdateState.CanUpdate : UpdateState.Latest);
        }
        catch (Exception ex)
        {
            Console.WriteLine("Check launcher update failed: " + ex);
            if (generation != _checkGeneration || !IsAttachedToWindow)
                return;

            SetState(UpdateState.Idle);
            Toast.MakeText(Context, "Failed to check update", ToastLength.Short)?.Show();
        }
    }

    void SetState(UpdateState state)
    {
        _state = state;
        ApplyUpdateButtonState(_checkButton, _newVersionBadge, state);
    }

    static string GetVerifyText(bool installed)
    {
        if (installed)
            return "Installed From " + GameApkTool.GameInstalledFromStoreName;

        if (GameApkTool.CurrentPackageInfo != null)
            return string.Format("Please Download Game Official From {0}", GameApkTool.GameInstalledFromStoreName);

        return "Please Download Game Official From Play Store Or Galaxy Store";
    }

    static string GetLauncherBuildDateText() =>
        long.TryParse(AppInfo.BuildString, out var ts) ? FormatUnixBuildDate(ts) : "-";
}
