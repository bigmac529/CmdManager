using System.Net.Http;
using System.Windows;
using CmdManager.Core.Contracts;
using CmdManager.Core.Http;

namespace CmdManager.Client.Views;

public partial class ManageWorkspacesWindow : Window
{
    private sealed record Row(WorkspaceDto Workspace)
    {
        public string Display => Workspace.IsDefault
            ? $"{Workspace.Name}  (default, {Workspace.CommandCount} commands, {Workspace.AssetCount} assets)"
            : $"{Workspace.Name}  ({Workspace.CommandCount} commands, {Workspace.AssetCount} assets)";
    }

    public ManageWorkspacesWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ReloadAsync();
    }

    public bool Changed { get; private set; }

    private WorkspaceDto? Selected => (WorkspaceList.SelectedItem as Row)?.Workspace;

    private async Task ReloadAsync()
    {
        try
        {
            var selectedId = Selected?.Id;
            var list = await App.Api.ListWorkspacesAsync();
            WorkspaceList.ItemsSource = list.Select(w => new Row(w)).ToList();
            if (selectedId is int id)
                WorkspaceList.SelectedItem = WorkspaceList.Items.OfType<Row>().FirstOrDefault(r => r.Workspace.Id == id);
            StatusText.Text = "";
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Ask(this, "New workspace", "Workspace name (e.g. Work, Personal):");
        if (string.IsNullOrWhiteSpace(name))
            return;
        try
        {
            await App.Api.CreateWorkspaceAsync(new WorkspaceUpsertRequest(name.Trim()));
            Changed = true;
            await ReloadAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or ArgumentException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var current = Selected;
        if (current is null)
            return;
        var name = InputDialog.Ask(this, "Rename workspace", "New name:", current.Name);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == current.Name)
            return;
        try
        {
            await App.Api.RenameWorkspaceAsync(current.Id, new WorkspaceUpsertRequest(name.Trim()));
            Changed = true;
            await ReloadAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or ArgumentException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var current = Selected;
        if (current is null)
            return;
        if (MessageBox.Show(this,
                $"Delete workspace \"{current.Name}\"?\nIts commands and assets are removed from the server. Local files for this workspace stay on disk until you delete them.",
                "Delete workspace", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;
        try
        {
            await App.Api.DeleteWorkspaceAsync(current.Id);
            Changed = true;
            await ReloadAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            StatusText.Text = ex.Message;
        }
    }
}
