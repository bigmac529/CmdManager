using System.IO;
using System.Net.Http;
using System.Windows;
using CmdManager.Client.Services;
using CmdManager.Core.Contracts;
using CmdManager.Core.Http;
using Microsoft.Win32;

namespace CmdManager.Client.Views;

public partial class SettingsWindow : Window
{
    private static ClientSettings Settings => App.Settings;

    public SettingsWindow()
    {
        InitializeComponent();
        FolderBox.Text = Settings.CommandFolder;
        RunnerBox.Text = Settings.CsxRunner;
        WrapperBox.IsChecked = Settings.GenerateCmdWrappers;
        EditorBox.Text = Settings.ExternalEditor;
        SyncMinutesBox.Text = Settings.BackgroundSyncMinutes.ToString();
        KeepOpenBox.IsChecked = Settings.KeepRunWindowOpen;
        ServerText.Text = $"Server: {Settings.ServerUrl}  (change it on the login window)  ·  Data: {AppPaths.DataDir}";
        ConfirmEverySwitchBox.IsChecked = App.Approvals.RequireConfirmEverySwitch;
        MachineText.Text = $"This PC: {Environment.MachineName}";
        RefreshStatus();
        Loaded += async (_, _) =>
        {
            await CheckDotnetScriptAsync();
            await LoadApprovalsAsync();
        };
    }

    private sealed record ApprovalRow(int Id, string Display);

    private async Task LoadApprovalsAsync()
    {
        try
        {
            var workspaces = await App.Api.ListWorkspacesAsync();
            App.Approvals.BindScope(Settings.ServerUrl, App.Session.Current?.User.Id);
            ApprovalList.ItemsSource = workspaces.Select(w => new ApprovalRow(w.Id,
                $"{w.Name}: {(App.Approvals.IsApproved(w.Id) ? "approved on this PC" : "not approved")}")).ToList();
            ApprovalList.DisplayMemberPath = "Display";
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            ApprovalList.ItemsSource = App.Approvals.CurrentApprovedIds
                .Select(id => new ApprovalRow(id, $"Workspace {id}: approved on this PC")).ToList();
            ApprovalList.DisplayMemberPath = "Display";
            StatusText.Text = "Could not refresh workspace list: " + ex.Message;
        }
    }

    private async void RevokeApproval_Click(object sender, RoutedEventArgs e)
    {
        if (ApprovalList.SelectedItem is not ApprovalRow row)
            return;
        App.Approvals.Revoke(row.Id);
        App.Approvals.Save(AppPaths.WorkspaceApprovalsFile);
        if (App.ActiveWorkspace?.Id == row.Id)
            App.WorkspaceSyncBlocked = true;
        StatusText.Text = "Approval revoked. This workspace will not be synced to this PC until you approve it again.";
        await LoadApprovalsAsync();
    }

    private async void ApproveWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (ApprovalList.SelectedItem is not ApprovalRow row)
            return;
        App.Approvals.Approve(row.Id);
        App.Approvals.Save(AppPaths.WorkspaceApprovalsFile);
        var active = App.ActiveWorkspace?.Id == row.Id;
        if (!active)
        {
            StatusText.Text = "Workspace approved for this PC. It will download when you switch to it.";
        }
        else if (!App.WorkspaceSyncBlocked)
        {
            // Already active and syncing. Approving again must not block the current workspace.
            StatusText.Text = "Workspace approved for this PC.";
        }
        else if (App.Approvals.RequireConfirmEverySwitch)
        {
            StatusText.Text = "Workspace approved for this PC. Use Sync now to confirm the download.";
        }
        else
        {
            // Stay blocked until the main window activates the workspace and retargets PATH.
            StatusText.Text = "Workspace approved for this PC. Close Settings to download it and update PATH.";
        }
        await LoadApprovalsAsync();
    }

    private void RefreshStatus()
    {
        var onPath = UserEnvironment.IsOnUserPath(App.EffectivePathFolder);
        PathStatus.Text = onPath ? "On your user PATH: yes" : "On your user PATH: no" + (Settings.ManagePath ? "" : " (PATH management turned off)");
        var cmds = UserEnvironment.GetCmds();
        CmdsStatus.Text = $"CMDS = {cmds ?? "(not set)"}";

        var status = CsxIntegration.GetStatus();
        CsxStatusText.Text = ".csx executable from command line: " + status.Summary;
        CsxDetailText.Text = $"PATHEXT has .CSX: {(status.PathExtOk ? "yes" : "no")}\n"
                             + $".csx → {status.AssociationProgId ?? "(none)"}\n"
                             + $"open: {status.OpenCommand ?? "(none)"}"
                             + (status.UserChoiceProgId is null ? "" : $"\nExplorer 'Open with' choice: {status.UserChoiceProgId}");
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Command folder", InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : AppPaths.DataDir };
        if (d.ShowDialog(this) == true)
            FolderBox.Text = d.FolderName;
    }

    private void ApplyFolder_Click(object sender, RoutedEventArgs e)
    {
        string newFolder;
        try
        {
            newFolder = Path.GetFullPath(FolderBox.Text.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            StatusText.Text = ex.Message;
            return;
        }

        var old = App.EffectivePathFolder;
        if (string.Equals(Settings.CommandFolder.TrimEnd('\\'), newFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return;
        if (App.WorkspaceSyncBlocked)
        {
            StatusText.Text = "This workspace is not approved for this PC, so the command folder and PATH were left unchanged.";
            return;
        }
        try
        {
            if (Directory.Exists(newFolder) && !CmdManager.Core.Workspaces.DirectoryLink.IsLink(newFolder)
                && Directory.EnumerateFileSystemEntries(newFolder).Any())
            {
                StatusText.Text = $"{newFolder} already contains files. Choose an empty folder so those files are not absorbed into the active workspace.";
                return;
            }

            if (Directory.Exists(newFolder) && !CmdManager.Core.Workspaces.DirectoryLink.IsLink(newFolder)
                && !Directory.EnumerateFileSystemEntries(newFolder).Any())
                Directory.Delete(newFolder);

            Settings.CommandFolder = newFolder;
            Settings.ManagePath = true;
            Settings.Save();
            if (App.ActiveWorkspace is { } ws)
            {
                var activation = App.Layout.Activate(ws.Id);
                App.ActiveFilesFolder = activation.FilesFolder;
                App.EffectivePathFolder = activation.PathFolder;
                UserEnvironment.EnsureOnPath(activation.PathFolder, old);
                if (!string.Equals(old, activation.PathFolder, StringComparison.OrdinalIgnoreCase))
                    UserEnvironment.RemoveFromPath(old);
                UserEnvironment.SetCmds(activation.PathFolder);
            }
            else
            {
                Directory.CreateDirectory(newFolder);
                UserEnvironment.EnsureOnPath(newFolder, old);
                UserEnvironment.SetCmds(newFolder);
                App.EffectivePathFolder = newFolder;
            }
            StatusText.Text = $"Command folder moved to {newFolder}. PATH and CMDS now point at the active workspace. The old folder {old} was left in place.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = ex.Message;
        }
        RefreshStatus();
    }

    private void AddToPath_Click(object sender, RoutedEventArgs e)
    {
        Settings.ManagePath = true;
        Settings.Save();
        UserEnvironment.EnsureOnPath(App.EffectivePathFolder);
        UserEnvironment.SetCmds(App.EffectivePathFolder);
        StatusText.Text = "Added. Open a new cmd window to pick up the change.";
        RefreshStatus();
    }

    private void RemoveFromPath_Click(object sender, RoutedEventArgs e)
    {
        Settings.ManagePath = false; // don't re-add on next start
        Settings.Save();
        UserEnvironment.RemoveFromPath(App.EffectivePathFolder);
        if (string.Equals(UserEnvironment.GetCmds(), App.EffectivePathFolder, StringComparison.OrdinalIgnoreCase))
            UserEnvironment.SetCmds(null);
        StatusText.Text = "Removed from PATH (and CMDS cleared). It will not be re-added until you press 'Add to PATH'.";
        RefreshStatus();
    }

    private void RepairCsx_Click(object sender, RoutedEventArgs e)
    {
        SaveRunner();
        try
        {
            var log = CsxIntegration.Repair(Settings);
            StatusText.Text = log.Count == 0 ? "Already set up." : string.Join("\n", log);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            StatusText.Text = ex.Message;
        }
        RefreshStatus();
    }

    private void RemoveCsx_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var log = CsxIntegration.Remove(Settings);
            StatusText.Text = log.Count == 0 ? "Nothing to remove." : string.Join("\n", log);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            StatusText.Text = ex.Message;
        }
        RefreshStatus();
    }

    private async Task CheckDotnetScriptAsync()
    {
        DotnetScriptStatus.Text = "Checking for dotnet-script...";
        var installed = await DotnetTools.IsDotnetScriptInstalledAsync();
        DotnetScriptStatus.Text = installed switch
        {
            true => "dotnet-script: installed",
            false => "dotnet-script: not installed",
            null => "dotnet-script: the .NET SDK (dotnet.exe) was not found"
        };
        InstallButton.Visibility = installed == false ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        InstallButton.IsEnabled = false;
        DotnetScriptStatus.Text = "Installing dotnet-script (dotnet tool install -g dotnet-script)...";
        try
        {
            var (ok, output) = await DotnetTools.InstallDotnetScriptAsync();
            StatusText.Text = ok ? "dotnet-script installed. Open a new cmd window so %USERPROFILE%\\.dotnet\\tools is on PATH." : output;
        }
        catch (InvalidOperationException ex)
        {
            StatusText.Text = ex.Message;
        }
        InstallButton.IsEnabled = true;
        await CheckDotnetScriptAsync();
    }

    private void BrowseEditor_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*", Title = "External editor" };
        if (d.ShowDialog(this) == true)
            EditorBox.Text = d.FileName;
    }

    private void SaveRunner()
    {
        var runner = string.IsNullOrWhiteSpace(RunnerBox.Text) ? "dotnet script" : RunnerBox.Text.Trim();
        var changed = !string.Equals(runner, Settings.CsxRunner, StringComparison.Ordinal);
        Settings.CsxRunner = runner;
        Settings.Save();
        if (changed && Settings.ManageCsxIntegration)
        {
            try
            {
                CsxIntegration.Repair(Settings); // point the association at the new runner
            }
            catch (InvalidOperationException ex)
            {
                StatusText.Text = ex.Message;
            }
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveRunner();
        Settings.GenerateCmdWrappers = WrapperBox.IsChecked;
        Settings.ExternalEditor = string.IsNullOrWhiteSpace(EditorBox.Text) ? "notepad.exe" : EditorBox.Text.Trim();
        Settings.BackgroundSyncMinutes = int.TryParse(SyncMinutesBox.Text, out var m) && m >= 0 ? Math.Min(m, 1440) : 5;
        Settings.KeepRunWindowOpen = KeepOpenBox.IsChecked == true;
        Settings.Save();
        App.Approvals.RequireConfirmEverySwitch = ConfirmEverySwitchBox.IsChecked == true;
        App.Approvals.Save(AppPaths.WorkspaceApprovalsFile);
        DialogResult = true;
    }
}
