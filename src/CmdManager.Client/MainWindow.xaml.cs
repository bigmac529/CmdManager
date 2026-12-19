using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using CmdManager.Client.Services;
using CmdManager.Client.Views;
using CmdManager.Core;
using CmdManager.Core.Contracts;
using CmdManager.Core.Http;
using CmdManager.Core.Sync;
using CmdManager.Core.Workspaces;
using Microsoft.Win32;

namespace CmdManager.Client;

/// <summary>
/// Library list + preview, command actions, and the two sync directions:
/// DB → folder ("Sync now", on start, every few minutes, after each save) and folder → DB ("Sync local changes to DB").
/// A FileSystemWatcher on the command folder only counts pending local changes; it never uploads by itself.
/// </summary>
public partial class MainWindow : Window
{
    private readonly ObservableCollection<LibraryItem> _items = [];
    private readonly ICollectionView _view;
    private readonly DispatcherTimer _syncTimer = new();
    private readonly DispatcherTimer _watchDebounce = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private FileSystemWatcher? _watcher;
    private bool _busy;
    private bool _switchingWorkspace;
    private Task? _recoverInFlight;
    private bool _closingForLogin;
    private bool _loadingWorkspaces;

    public MainWindow()
    {
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = o => o is LibraryItem item && FilterItem(item);
        ItemsList.ItemsSource = _view;
        _syncTimer.Tick += async (_, _) => await PullAsync(background: true);
        _watchDebounce.Tick += (_, _) =>
        {
            _watchDebounce.Stop();
            UpdatePendingCount();
        };
        Loaded += async (_, _) => await StartupAsync();
        Closing += MainWindow_Closing;
    }

    public bool IsSwitchingToLogin => _closingForLogin;

    private static ClientSettings Settings => App.Settings;
    /// <summary>Real files for the active workspace (not the PATH junction).</summary>
    private static string Folder => App.ActiveFilesFolder;
    /// <summary>Folder currently on PATH / in CMDS.</summary>
    private static string PathFolder => App.EffectivePathFolder;
    private LibraryItem? Selected => ItemsList.SelectedItem as LibraryItem;

    // ------------------------------------------------------------ lifecycle

    private async Task StartupAsync()
    {
        UserText.Text = App.Session.Current?.User.UserName is { } u ? $"Signed in as {u}" : "";
        App.WorkspaceSyncBlocked = true; // fail closed until a workspace is resolved and approved
        await LoadWorkspacesAsync(selectActive: true);
        PreserveLegacyCommandFolder();
        await EnsureActiveWorkspaceReadyAsync(promptIfNeeded: true);
        EnsureEnvironment();                 // first-run "installation": folder, PATH, CMDS, .csx integration
        await RefreshListAsync();
        await PullAsync(background: false);  // startup sync (DB → folder)
        StartWatcher();
        ConfigureTimer();
    }

    /// <summary>Stops background work and closes without shutting the app down (logout / expired session).</summary>
    public void CloseForLogin()
    {
        _closingForLogin = true;
        StopBackgroundWork();
        foreach (var w in OwnedWindows.OfType<Window>().ToList())
            w.Close();
        Close();
    }

    private void StopBackgroundWork()
    {
        _syncTimer.Stop();
        _watchDebounce.Stop();
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e) => StopBackgroundWork();

    private void ConfigureTimer()
    {
        _syncTimer.Stop();
        if (Settings.BackgroundSyncMinutes > 0)
        {
            _syncTimer.Interval = TimeSpan.FromMinutes(Settings.BackgroundSyncMinutes);
            _syncTimer.Start();
        }
    }

    // ------------------------------------------------------------ environment (PATH, CMDS, .csx)

    private void EnsureEnvironment()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (Settings.ManagePath)
            {
                UserEnvironment.EnsureOnPath(PathFolder);
                UserEnvironment.SetCmds(PathFolder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppPaths.Log("Environment setup failed: " + ex.Message);
            SyncStatus.Text = "Could not update PATH: " + ex.Message;
        }

        if (Settings.ManageCsxIntegration && !CsxIntegration.GetStatus().IsWorking)
        {
            try
            {
                CsxIntegration.Repair(Settings);
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                AppPaths.Log(".csx integration not set up: " + ex.Message);
            }
        }

        UpdateEnvironmentStatus();
    }

    public void UpdateEnvironmentStatus()
    {
        var onPath = UserEnvironment.IsOnUserPath(PathFolder);
        FolderStatus.Text = $"Command folder: {PathFolder}" + (onPath ? " (on PATH)" : " (not on PATH)");
        FolderStatus.Foreground = onPath ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.DarkRed;
        CsxStatus.Text = ".csx executable: " + CsxIntegration.GetStatus().Summary;
        var ws = App.ActiveWorkspace;
        if (App.WorkspaceSyncBlocked)
        {
            WorkspaceStatus.Text = ws is null
                ? "Workspace list unavailable — files were not downloaded"
                : $"Workspace \"{ws.Name}\" is not approved for {Environment.MachineName} — files were not downloaded";
            WorkspaceStatus.Foreground = System.Windows.Media.Brushes.DarkRed;
        }
        else
        {
            WorkspaceStatus.Text = ws is null ? "Workspace: (none)" : $"Workspace: {ws.Name}";
            WorkspaceStatus.Foreground = System.Windows.Media.Brushes.Black;
        }
    }

    // ------------------------------------------------------------ list

    private async Task RefreshListAsync()
    {
        try
        {
            var commandsTask = App.Api.ListCommandsAsync();
            var assetsTask = App.Api.ListAssetsAsync();
            var items = (await commandsTask).Select(LibraryItem.From).Concat((await assetsTask).Select(LibraryItem.From))
                .OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
            var selectedPath = Selected?.RelativePath;
            _items.Clear();
            foreach (var i in items)
                _items.Add(i);
            if (selectedPath is not null)
                ItemsList.SelectedItem = _items.FirstOrDefault(i => i.RelativePath.Equals(selectedPath, StringComparison.OrdinalIgnoreCase));
            Title = $"CmdManager - {_items.Count(i => i.IsCommand)} commands, {_items.Count(i => !i.IsCommand)} assets";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            SyncStatus.Text = "Could not load the library: " + ex.Message;
        }
    }

    private bool FilterItem(LibraryItem item)
    {
        var type = TypeFilter?.SelectedIndex ?? 0;
        if (type == 1 && !item.IsCommand || type == 2 && item.IsCommand)
            return false;
        var q = SearchBox?.Text?.Trim();
        return string.IsNullOrEmpty(q) || item.Matches(q);
    }

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => _view?.Refresh();
    private void Filter_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => _view?.Refresh();

    private async void ItemsList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var item = Selected;
        Preview.Text = "";
        Preview.SyntaxHighlighting = null;
        if (item is null)
        {
            PreviewTitle.Text = PreviewInfo.Text = "";
            return;
        }

        PreviewTitle.Text = item.RelativePath;
        PreviewInfo.Text = $"{item.KindText} · {item.SizeText} · updated {item.UpdatedText}"
                           + (string.IsNullOrEmpty(item.Description) ? "" : $"\n{item.Description}")
                           + (item.Tags.Length == 0 ? "" : $"\nTags: {item.TagsText}");
        try
        {
            string? text = null;
            if (item.IsEditable)
                text = (await App.Api.GetCommandAsync(item.Id)).TextContent;
            else if (item.Size <= 256 * 1024)
            {
                var bytes = await App.Api.GetContentAsync(item.ToManifestEntry());
                if (TextContent.TryDecode(bytes, out var decoded))
                    text = decoded;
            }
            if (Selected != item)
                return;
            Preview.SyntaxHighlighting = SyntaxHighlighting.ForFile(item.Name);
            Preview.Text = text ?? $"(binary file, {item.SizeText})";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Preview.Text = "Could not load: " + ex.Message;
        }
    }

    private void ItemsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Edit_Click(sender, e);

    private void ItemsList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Edit_Click(sender, e);
        else if (e.Key == Key.Delete) Delete_Click(sender, e);
        else if (e.Key == Key.F2) Rename_Click(sender, e);
    }

    // ------------------------------------------------------------ command actions

    private void New_Executed(object sender, ExecutedRoutedEventArgs e) => New_Click(sender, e);

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NewCommandWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Created.Count == 0)
            return;
        foreach (var c in dialog.Created)
            await WriteLocalAsync(new ManifestEntry(LibraryItemType.Command, c.Id, c.RelativePath, c.Sha256, c.Size, c.UpdatedUtc));
        await RefreshListAsync();
        var first = dialog.Created.FirstOrDefault(c => c.Kind is CommandKind.Csx or CommandKind.Ps1) ?? dialog.Created[0];
        ItemsList.SelectedItem = _items.FirstOrDefault(i => i.IsCommand && i.Id == first.Id);
        OpenEditor(first.Id);
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item is null)
            return;
        if (!item.IsEditable)
        {
            MessageBox.Show(this, $"{item.RelativePath} is a binary {(item.IsCommand ? "command" : "asset")} and cannot be edited as text.\n"
                + "Replace it by editing the file in the command folder and pressing 'Sync local changes to DB'.",
                "CmdManager", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        OpenEditor(item.Id);
    }

    private async void OpenEditor(int commandId)
    {
        try
        {
            var cmd = await App.Api.GetCommandAsync(commandId);
            var editor = new EditorWindow(cmd) { Owner = this };
            editor.Saved += async (_, saved) =>
            {
                await WriteLocalAsync(new ManifestEntry(LibraryItemType.Command, saved.Id, saved.RelativePath, saved.Sha256, saved.Size, saved.UpdatedUtc));
                await RefreshListAsync();
            };
            editor.Show();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowError(ex);
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item is null)
            return;
        var newPath = InputDialog.Ask(this, "Rename", "New path (folder/name.ext):", item.RelativePath);
        if (newPath is null || newPath.Trim() == item.RelativePath)
            return;
        if (!LibraryPath.TryParse(newPath, out var lp, out var error))
        {
            MessageBox.Show(this, error, "Rename", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            ManifestEntry stored;
            if (item.IsCommand)
            {
                var c = await App.Api.GetCommandAsync(item.Id);
                // Content omitted = kept; kind is re-derived from the new extension.
                var updated = await App.Api.UpdateCommandAsync(item.Id, new CommandUpsertRequest(lp.Value, Description: c.Description, Tags: c.Tags, ExpectedSha256: c.Sha256));
                stored = new ManifestEntry(LibraryItemType.Command, updated.Id, updated.RelativePath, updated.Sha256, updated.Size, updated.UpdatedUtc);
            }
            else
            {
                var a = await App.Api.UpdateAssetAsync(item.Id, new AssetUpdateRequest(lp.Value, item.Description));
                stored = new ManifestEntry(LibraryItemType.Asset, a.Id, a.RelativePath, a.Sha256, a.Size, a.UpdatedUtc);
            }
            App.Sync.RemoveLocal(Folder, item.RelativePath);
            await WriteLocalAsync(stored);
            await RefreshListAsync();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowError(ex);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item is null)
            return;
        if (MessageBox.Show(this, $"Delete {item.RelativePath} from your library?\nThe copy in the command folder is removed too.",
                "Delete", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;
        try
        {
            if (item.IsCommand)
                await App.Api.DeleteCommandAsync(item.Id, item.Sha256);
            else
                await App.Api.DeleteAssetAsync(item.Id, item.Sha256);
            App.Sync.RemoveLocal(Folder, item.RelativePath);
            await RefreshListAsync();
            UpdatePendingCount();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowError(ex);
        }
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item is null)
            return;
        if (App.WorkspaceSyncBlocked)
        {
            MessageBox.Show(this, $"This workspace is not approved for {Environment.MachineName}, so its files were not written or run.",
                "CmdManager", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var args = InputDialog.Ask(this, "Run", $"Arguments for {item.Name}:");
        if (args is null)
            return;
        try
        {
            var path = await App.Sync.WriteLocalAsync(Folder, item.ToManifestEntry());
            CommandRunner.Run(path, args, Settings, PathFolder);
        }
        catch (Exception ex) when (IsExpected(ex) || ex is System.ComponentModel.Win32Exception)
        {
            ShowError(ex);
        }
    }

    // ------------------------------------------------------------ sync

    private void Refresh_Executed(object sender, ExecutedRoutedEventArgs e) => SyncNow_Click(sender, e);

    private async void SyncNow_Click(object sender, RoutedEventArgs e)
    {
        await RecoverWorkspaceAsync(promptIfNeeded: true);
        await PullAsync(background: false);
        await RefreshListAsync();
    }

    /// <summary>DB → folder: write new/changed files, delete files removed from the DB (only ones this app wrote).</summary>
    private async Task PullAsync(bool background)
    {
        if (_busy || _switchingWorkspace || !App.Session.IsLoggedIn)
            return;
        if (App.ActiveWorkspace is null)
            await RecoverWorkspaceAsync(promptIfNeeded: !background);
        if (App.WorkspaceSyncBlocked)
        {
            SyncStatus.Text = App.ActiveWorkspace is null
                ? "Sync blocked: the workspace list could not be loaded."
                : $"Sync blocked: workspace is not approved for {Environment.MachineName}.";
            return;
        }
        _busy = true;
        try
        {
            SyncStatus.Text = "Syncing...";
            var progress = new Progress<string>(s => SyncStatus.Text = s);
            var r = await App.Sync.PullAsync(Folder, progress);
            var parts = new List<string>();
            if (r.Downloaded > 0) parts.Add($"{r.Downloaded} updated");
            if (r.DeletedLocal > 0) parts.Add($"{r.DeletedLocal} removed");
            if (r.Errors.Count > 0) parts.Add($"{r.Errors.Count} error(s)");
            SyncStatus.Text = $"Synced {DateTime.Now:HH:mm}" + (parts.Count > 0 ? ": " + string.Join(", ", parts) : "");
            SetPending(r.PendingLocal);
            if (r.Errors.Count > 0)
            {
                AppPaths.Log("Sync errors:\n  " + string.Join("\n  ", r.Errors));
                if (!background)
                    ConfirmListDialog.Show(this, "Sync", "Some files could not be written (in use?):", r.Errors);
            }
            if (background && r.Downloaded + r.DeletedLocal > 0)
                await RefreshListAsync();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            SyncStatus.Text = $"Sync failed {DateTime.Now:HH:mm}: {ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Folder → DB, after confirmation; conflicts are resolved one by one.</summary>
    private async void Push_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _switchingWorkspace)
            return;
        if (App.WorkspaceSyncBlocked)
        {
            MessageBox.Show(this, $"This workspace is not approved for {Environment.MachineName}. Approve it before syncing local changes.",
                "CmdManager", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _busy = true;
        PushButton.IsEnabled = false;
        try
        {
            SyncStatus.Text = "Comparing the command folder with the library...";
            var plan = await App.Sync.PlanAsync(Folder);
            var uploads = plan.Uploads.ToList();
            var deletes = plan.RemoteDeletes.ToList();
            var conflicts = plan.Conflicts.ToList();
            if (uploads.Count + deletes.Count + conflicts.Count == 0)
            {
                SyncStatus.Text = "No local changes to upload.";
                SetPending([]);
                return;
            }

            if (uploads.Count + deletes.Count > 0)
            {
                var lines = uploads.Select(u => $"UPLOAD  {u.RelativePath}   ({u.Reason})")
                    .Concat(deletes.Select(d => $"DELETE  {d.RelativePath}   (deleted locally → delete from the DB)"));
                var header = $"Send these local changes to the database?\n{uploads.Count} upload(s), {deletes.Count} deletion(s)"
                             + (conflicts.Count > 0 ? $"; {conflicts.Count} conflict(s) will be asked about next." : ".");
                if (!ConfirmListDialog.Confirm(this, "Sync local changes to DB", header, lines, "Sync to DB"))
                {
                    SyncStatus.Text = "Cancelled.";
                    return;
                }
            }

            var resolutions = new Dictionary<string, ConflictResolution>(StringComparer.OrdinalIgnoreCase);
            ConflictResolution? forAll = null;
            for (var i = 0; i < conflicts.Count; i++)
            {
                if (forAll is { } all)
                {
                    resolutions[conflicts[i].RelativePath] = all == ConflictResolution.KeepBoth && !(conflicts[i].LocalExists && conflicts[i].ServerExists)
                        ? ConflictResolution.Skip : all;
                    continue;
                }
                var d = new ConflictDialog(conflicts[i], i + 1, conflicts.Count) { Owner = this };
                d.ShowDialog();
                resolutions[conflicts[i].RelativePath] = d.Resolution;
                if (d.ApplyToAll)
                    forAll = d.Resolution;
            }

            var progress = new Progress<string>(s => SyncStatus.Text = s);
            var result = await App.Sync.PushAsync(plan, resolutions, progress);
            SyncStatus.Text = $"Sent {DateTime.Now:HH:mm}: {result.Uploaded} uploaded, {result.DeletedRemote} deleted"
                              + (result.Downloaded > 0 ? $", {result.Downloaded} downloaded" : "");
            var problems = result.NewConflicts.Select(p => $"CHANGED ON SERVER  {p}   (not overwritten; press the button again)")
                .Concat(result.Errors).ToList();
            if (problems.Count > 0)
                ConfirmListDialog.Show(this, "Sync local changes to DB", "Some files were not sent:", problems);
            await RefreshListAsync();
            UpdatePendingCount();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowError(ex);
        }
        finally
        {
            _busy = false;
            PushButton.IsEnabled = true;
        }
    }

    private async Task WriteLocalAsync(ManifestEntry entry)
    {
        if (App.WorkspaceSyncBlocked)
            return;
        try
        {
            await App.Sync.WriteLocalAsync(Folder, entry);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            SyncStatus.Text = $"Could not write {entry.RelativePath} locally: {ex.Message}";
        }
    }

    // ------------------------------------------------------------ folder watcher

    private void StartWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!Directory.Exists(Folder))
            return;
        _watcher = new FileSystemWatcher(Folder)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        FileSystemEventHandler onChange = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _watchDebounce.Stop();
            _watchDebounce.Start();
        });
        _watcher.Changed += onChange;
        _watcher.Created += onChange;
        _watcher.Deleted += onChange;
        _watcher.Renamed += (s, e) => onChange(s, e);
        _watcher.EnableRaisingEvents = true;
    }

    private async void UpdatePendingCount()
    {
        try
        {
            var folder = Folder;
            var changes = await Task.Run(() => App.Sync.DetectLocalChanges(folder));
            SetPending(changes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.Log("Local change scan failed: " + ex.Message);
        }
    }

    private void SetPending(IReadOnlyCollection<SyncItem> pending)
    {
        PendingStatus.Text = pending.Count == 0 ? "" : $"{pending.Count} local change(s) pending";
        PendingStatus.ToolTip = pending.Count == 0 ? null
            : string.Join("\n", pending.Take(30).Select(p => $"{p.RelativePath}: {(p.IsLocalOnly ? "local only" : p.Reason)}"))
              + (pending.Count > 30 ? "\n..." : "") + "\n\nPress 'Sync local changes to DB' to send them.";
    }

    // ------------------------------------------------------------ import / settings / logout

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to import (e.g. your local clone of CMDs)" };
        if (dialog.ShowDialog(this) != true)
            return;
        var answer = MessageBox.Show(this,
            $"Import everything in\n{dialog.FolderName}\n(skipping bin, obj, .git, .vs and desktop.ini)?\n\n"
            + "Yes = overwrite library files that already exist with different content\nNo = keep existing library files",
            "Import folder", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Cancel)
            return;
        if (_switchingWorkspace)
            return;

        _busy = true;
        try
        {
            var progress = new Progress<string>(s => SyncStatus.Text = s);
            var importer = new FolderImporter(App.Api);
            var r = await importer.ImportAsync(dialog.FolderName, overwrite: answer == MessageBoxResult.Yes, progress);
            SyncStatus.Text = $"Imported: {r.Created} new, {r.Updated} updated, {r.Unchanged} unchanged, {r.Skipped} skipped, {r.Errors.Count} error(s)";
            if (r.Errors.Count > 0)
                ConfirmListDialog.Show(this, "Import folder", "Some files were not imported:", r.Errors.Select(x => $"{x.RelativePath}: {x.Error}"));
        }
        catch (Exception ex) when (IsExpected(ex) || ex is DirectoryNotFoundException)
        {
            ShowError(ex);
        }
        finally
        {
            _busy = false;
        }
        await PullAsync(background: false);
        await RefreshListAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(PathFolder);
        CommandRunner.OpenFolder(PathFolder);
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var oldFolder = PathFolder;
        new SettingsWindow { Owner = this }.ShowDialog();
        ConfigureTimer();
        UpdateEnvironmentStatus();
        await RecoverWorkspaceAsync(promptIfNeeded: false);
        if (!string.Equals(oldFolder, PathFolder, StringComparison.OrdinalIgnoreCase) || !App.WorkspaceSyncBlocked)
        {
            StartWatcher();
            await PullAsync(background: false);
        }
        else
        {
            UpdateEnvironmentStatus();
        }
    }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        StopBackgroundWork();
        try
        {
            await App.Api.LogoutAsync();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            AppPaths.Log("Logout: " + ex.Message);
        }
        ((App)Application.Current).ReturnToLogin(null);
    }

    // ------------------------------------------------------------ workspaces

    /// <summary>
    /// Moves a pre-workspace command folder into the workspace that already owned those local files.
    /// This does not download anything and does not approve a different workspace.
    /// </summary>
    private void PreserveLegacyCommandFolder()
    {
        var layout = App.Layout;
        if (!layout.PathFolderHasLegacyFiles())
            return;
        var loaded = WorkspaceBox.Items.OfType<WorkspaceDto>().ToList();
        var ownerId = loaded.FirstOrDefault(w => w.Id == Settings.ActiveWorkspaceId)?.Id
                      ?? loaded.FirstOrDefault(w => w.IsDefault)?.Id
                      ?? App.ActiveWorkspace?.Id;
        if (ownerId is not int id)
            return;
        layout.MigrateLegacyPathFolder(id);
        layout.MigrateLegacySyncState(id, AppPaths.SyncStateFile);
        // Recreate the PATH junction so commands already on this PC stay runnable even if the user
        // declines downloading this workspace from the server.
        var activation = layout.Activate(id);
        App.ActiveFilesFolder = activation.FilesFolder;
        App.EffectivePathFolder = activation.PathFolder;
    }

    /// <summary>
    /// Reloads workspaces after a failed startup list. Prompts only when <paramref name="promptIfNeeded"/> is true
    /// and the workspace still needs approval. Background recovery never opens the confirmation dialog.
    /// </summary>
    private async Task RecoverWorkspaceAsync(bool promptIfNeeded)
    {
        while (_recoverInFlight is { IsCompleted: false } inflight)
        {
            try
            {
                await inflight;
            }
            catch (Exception ex)
            {
                // The earlier attempt failed. This caller retries instead of rethrowing that failure.
                AppPaths.Log("Workspace recovery: " + ex.Message);
            }
        }

        if (App.ActiveWorkspace is not null && !App.WorkspaceSyncBlocked)
            return;

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _recoverInFlight = done.Task;
        try
        {
            var previousFolder = App.ActiveFilesFolder;
            if (App.ActiveWorkspace is null)
            {
                await LoadWorkspacesAsync(selectActive: true);
                PreserveLegacyCommandFolder();
            }

            if (App.ActiveWorkspace is { } workspace)
            {
                App.Approvals.BindScope(Settings.ServerUrl, App.Session.Current?.User.Id);
                if (!App.Approvals.NeedsConfirmation(workspace.Id))
                    await EnsureActiveWorkspaceReadyAsync(promptIfNeeded: false);
                else if (promptIfNeeded)
                    await EnsureActiveWorkspaceReadyAsync(promptIfNeeded: true);
            }

            if (!string.Equals(previousFolder, App.ActiveFilesFolder, StringComparison.OrdinalIgnoreCase))
                StartWatcher();
            done.TrySetResult();
        }
        catch (Exception ex)
        {
            App.WorkspaceSyncBlocked = true;
            SyncStatus.Text = "Could not recover workspace: " + ex.Message;
            AppPaths.Log("Workspace recovery: " + ex);
            done.TrySetException(ex);
            _ = done.Task.Exception;
            if (!IsExpected(ex))
                throw;
        }
    }

    private async Task LoadWorkspacesAsync(bool selectActive)
    {
        _loadingWorkspaces = true;
        try
        {
            var list = await App.Api.ListWorkspacesAsync();
            WorkspaceBox.ItemsSource = list;
            var wanted = Settings.ActiveWorkspaceId ?? list.FirstOrDefault(w => w.IsDefault)?.Id ?? list.FirstOrDefault()?.Id;
            var selected = list.FirstOrDefault(w => w.Id == wanted) ?? list.FirstOrDefault();
            if (selectActive)
                WorkspaceBox.SelectedItem = selected;
            App.ActiveWorkspace = selected;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            SyncStatus.Text = "Could not load workspaces: " + ex.Message;
        }
        finally
        {
            _loadingWorkspaces = false;
        }
    }

    /// <summary>
    /// Confirms (when required) that the selected workspace may be downloaded to this PC, then retargets the
    /// PATH junction. On decline, PATH and local files stay as they were.
    /// </summary>
    private async Task<bool> EnsureActiveWorkspaceReadyAsync(bool promptIfNeeded)
    {
        var workspace = App.ActiveWorkspace ?? WorkspaceBox.SelectedItem as WorkspaceDto;
        if (workspace is null)
        {
            App.WorkspaceSyncBlocked = true;
            UpdateEnvironmentStatus();
            SyncStatus.Text = "No workspace is available, so files were not downloaded to this PC.";
            return false;
        }

        App.Approvals.BindScope(Settings.ServerUrl, App.Session.Current?.User.Id);
        var layout = App.Layout;

        if (promptIfNeeded && App.Approvals.NeedsConfirmation(workspace.Id))
        {
            IReadOnlyList<string> files;
            try
            {
                var manifest = await App.Api.GetManifestAsync(workspace.Id);
                files = manifest.Items.Select(i => i.RelativePath).ToList();
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                files = ["(could not list files: " + ex.Message + ")"];
            }

            var confirmed = WorkspaceSyncConfirmDialog.Confirm(this, workspace.Name, Environment.MachineName, files);
            if (!WorkspaceSyncGate.MaySync(App.Approvals, workspace.Id, confirmed))
            {
                App.WorkspaceSyncBlocked = true;
                UpdateEnvironmentStatus();
                SyncStatus.Text = $"Did not download workspace \"{workspace.Name}\" onto {Environment.MachineName}.";
                return false;
            }

            WorkspaceSyncGate.RecordApproval(App.Approvals, workspace.Id);
            App.Approvals.Save(AppPaths.WorkspaceApprovalsFile);
        }
        else if (!WorkspaceSyncGate.MaySync(App.Approvals, workspace.Id, userConfirmed: null))
        {
            App.WorkspaceSyncBlocked = true;
            UpdateEnvironmentStatus();
            return false;
        }

        App.BindWorkspace(workspace.Id);
        Settings.ActiveWorkspaceId = workspace.Id;
        Settings.Save();
        App.ActiveWorkspace = workspace;

        var previousPath = App.EffectivePathFolder;
        var activation = layout.Activate(workspace.Id);
        App.ActiveFilesFolder = activation.FilesFolder;
        App.EffectivePathFolder = activation.PathFolder;
        if (Settings.ManagePath)
        {
            UserEnvironment.EnsureOnPath(activation.PathFolder, previousFolder: string.Equals(previousPath, activation.PathFolder, StringComparison.OrdinalIgnoreCase) ? null : previousPath);
            UserEnvironment.SetCmds(activation.PathFolder);
        }

        App.WorkspaceSyncBlocked = false;
        UpdateEnvironmentStatus();
        return true;
    }

    private async void Workspace_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingWorkspaces || WorkspaceBox.SelectedItem is not WorkspaceDto next)
            return;
        if (App.ActiveWorkspace?.Id == next.Id && !App.WorkspaceSyncBlocked)
            return;
        if (_busy || _switchingWorkspace)
        {
            _loadingWorkspaces = true;
            WorkspaceBox.SelectedItem = App.ActiveWorkspace;
            _loadingWorkspaces = false;
            SyncStatus.Text = "Wait for the current sync or import to finish before switching workspaces.";
            return;
        }

        var previous = App.ActiveWorkspace;
        var previousBoundId = App.Api.WorkspaceId;
        var previousFiles = App.ActiveFilesFolder;
        var previousPath = App.EffectivePathFolder;
        var previousBlocked = App.WorkspaceSyncBlocked;
        _switchingWorkspace = true;
        var switched = false;
        try
        {
            var pending = Directory.Exists(Folder) ? App.Sync.DetectLocalChanges(Folder) : [];
            if (pending.Count > 0)
            {
                var answer = MessageBox.Show(this,
                    $"Workspace \"{previous?.Name}\" has {pending.Count} local change(s) that are not in the database.\n"
                    + "Those files stay in that workspace's folder and will not be overwritten.\n\nSwitch anyway?",
                    "Switch workspace", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    _loadingWorkspaces = true;
                    WorkspaceBox.SelectedItem = previous;
                    _loadingWorkspaces = false;
                    return;
                }
            }

            App.ActiveWorkspace = next;
            if (!await EnsureActiveWorkspaceReadyAsync(promptIfNeeded: true))
            {
                _loadingWorkspaces = true;
                WorkspaceBox.SelectedItem = previous;
                App.ActiveWorkspace = previous;
                _loadingWorkspaces = false;
                // Rebind the workspace that was actually in use. The selected workspace may never
                // have been activated, and binding it here would let a later pull write it into
                // the folder that is still on PATH.
                App.BindWorkspace(previousBoundId);
                App.ActiveFilesFolder = previousFiles;
                App.EffectivePathFolder = previousPath;
                App.WorkspaceSyncBlocked = previousBlocked;
                StartWatcher();
                UpdateEnvironmentStatus();
                return;
            }

            StartWatcher();
            await RefreshListAsync();
            switched = true;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ShowError(ex);
        }
        finally
        {
            _switchingWorkspace = false;
        }
        // Pull after the switch flag is cleared. PullAsync returns immediately while a switch is in progress.
        if (switched)
            await PullAsync(background: false);
    }

    private async void ManageWorkspaces_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _switchingWorkspace)
        {
            SyncStatus.Text = "Wait for the current sync or import to finish before managing workspaces.";
            return;
        }
        var dialog = new ManageWorkspacesWindow { Owner = this };
        dialog.ShowDialog();
        if (!dialog.Changed)
            return;
        _switchingWorkspace = true;
        try
        {
            var previousId = App.ActiveWorkspace?.Id;
            await LoadWorkspacesAsync(selectActive: true);
            if (App.ActiveWorkspace?.Id != previousId)
            {
                if (!await EnsureActiveWorkspaceReadyAsync(promptIfNeeded: true) && App.ActiveWorkspace is { } replacement)
                {
                    // The previous workspace is gone. Bind the replacement so the library list works, but do not
                    // download or retarget PATH until this PC approves it.
                    App.BindWorkspace(replacement.Id);
                    App.WorkspaceSyncBlocked = true;
                }
            }
            StartWatcher();
            await RefreshListAsync();
        }
        finally
        {
            _switchingWorkspace = false;
        }
        await PullAsync(background: false);
    }

    // ------------------------------------------------------------ helpers

    private static bool IsExpected(Exception ex) =>
        ex is ApiException or HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException;

    private void ShowError(Exception ex)
    {
        if (ex is ApiException { IsUnauthorized: true })
            return; // session expired: App returns to the Login window
        MessageBox.Show(this, ex.Message, "CmdManager", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
