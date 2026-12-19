using System.Windows;

namespace CmdManager.Client.Views;

public partial class WorkspaceSyncConfirmDialog : Window
{
    public WorkspaceSyncConfirmDialog(string workspaceName, string machineName, IEnumerable<string> files)
    {
        InitializeComponent();
        var list = files.ToList();
        HeaderText.Text = $"Download workspace \"{workspaceName}\" onto this PC ({machineName})?";
        DetailText.Text = list.Count == 0
            ? "This workspace has no files on the server yet. Approving it will point PATH and CMDS at an empty command folder for this workspace. Commands from the previous workspace will no longer run from cmd."
            : $"The following {list.Count} file(s) will be written under the command folder on this PC. Commands from the previously active workspace will no longer be on PATH.";
        Lines.ItemsSource = list.Count == 0 ? ["(empty workspace)"] : list;
    }

    public static bool Confirm(Window owner, string workspaceName, string machineName, IEnumerable<string> files) =>
        new WorkspaceSyncConfirmDialog(workspaceName, machineName, files) { Owner = owner }.ShowDialog() == true;

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
