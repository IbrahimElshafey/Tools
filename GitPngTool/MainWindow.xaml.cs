using GitPngTool.Behaviors;
using GitPngTool.Models;
using GitPngTool.Services;
using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GitPngTool;

/// <summary>
/// Thin UI layer. All real work lives in the Services namespace so it is easy to
/// test and extend (encode pipeline: Git -> manifest + blobs -> ZIP -> Brotli -> PNG, and the reverse).
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    #region Encode (Git -> PNG)

    private async void BtnLoadCommits_Click(object sender, RoutedEventArgs e)
    {
        string repoPath = TxtRepoPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(repoPath))
        {
            ShowError("Please enter a valid repository path.");
            return;
        }

        if (!int.TryParse(TxtCommitCount.Text.Trim(), out int commitCount) || commitCount <= 0)
        {
            ShowError("Please enter a valid positive number for commit count.");
            return;
        }

        SetLoading(true, $"Fetching last {commitCount} commits...");

        try
        {
            var commits = await GitService.GetLatestCommitsAsync(repoPath, count: commitCount);
            DgCommits.ItemsSource = commits;
            TxtCommitsHeader.Text = $"Latest {commitCount} Commits (the selected commit is the oldest one included; every commit up to HEAD is exported separately):";
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            SetLoading(false);
        }
    }

    private void BtnClearCommitFilter_Click(object sender, RoutedEventArgs e)
    {
        TxtCommitSearch.Text = string.Empty;
        GridFilter.Clear(DgCommits);
    }

    private async void BtnProcessEncode_Click(object sender, RoutedEventArgs e)
    {
        string repoPath = TxtRepoPath.Text.Trim();

        if (!Directory.Exists(repoPath))
        {
            ShowError("Please enter a valid repository path.");
            return;
        }

        if (DgCommits.SelectedItem is not CommitItem selectedCommit)
        {
            MessageBox.Show("Please select the oldest commit to include.", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"git_commits_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };

        if (dialog.ShowDialog() != true)
            return;

        string stagingDir = Path.Combine(Path.GetTempPath(), "GitPngExport_" + Guid.NewGuid().ToString("N"));
        string payload = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".br");

        SetLoading(true, "Exporting commits...");

        try
        {
            string? baseExclusive = await GitService.GetFirstParentAsync(repoPath, selectedCommit.Hash);
            string repositoryName = new DirectoryInfo(repoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Name;

            GitPngExportResult export = await GitService.ExportCommitRangeAsync(
                repoPath, baseExclusive, "HEAD", stagingDir, repositoryName);

            SetLoading(true, "Compressing archive...");
            await Task.Run(() => CompressionService.CompressDirectoryToBrotli(stagingDir, payload));

            SetLoading(true, "Writing PNG...");
            IReadOnlyList<string> images = await Task.Run(() => PngNoiseEncoder.EncodePayloadFile(payload, dialog.FileName));

            var message = new StringBuilder();
            message.AppendLine($"Success! {export.Manifest.Commits.Count} commit(s) exported as separate entries.");
            message.AppendLine($"Stored files: {export.Manifest.Files.Count}");
            message.AppendLine();
            message.AppendLine(images.Count == 1 ? "Created image:" : $"Created {images.Count} image parts:");
            foreach (string image in images)
                message.AppendLine(image);

            if (export.Warnings.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("Warnings:");
                foreach (string warning in export.Warnings)
                    message.AppendLine("- " + warning);
            }

            MessageBox.Show(message.ToString(), "Completed", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError($"Error processing encode: {ex.Message}");
        }
        finally
        {
            if (File.Exists(payload)) File.Delete(payload);
            TryDeleteDirectory(stagingDir);
            SetLoading(false);
        }
    }

    #endregion

    #region Decode (PNG -> Commits)

    private void BtnBrowsePng_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PNG Files (*.png)|*.png" };
        if (dlg.ShowDialog() == true)
            TxtPngPath.Text = dlg.FileName;
    }

    private async void BtnProcessDecode_Click(object sender, RoutedEventArgs e)
    {
        string targetRepo = TxtDecodeRepoPath.Text.Trim();
        string pngPath = TxtPngPath.Text.Trim();

        if (string.IsNullOrWhiteSpace(targetRepo) || !File.Exists(pngPath))
        {
            ShowError("Please ensure both target repo path and PNG path are valid.");
            return;
        }

        if (!TryParseIndex(TxtFromIndex.Text, out int fromIndex) || !TryParseOptionalIndex(TxtToIndex.Text, out int? toIndex))
        {
            ShowError("Commit indexes must be non-negative whole numbers (or empty for 'To').");
            return;
        }

        var options = new RestoreOptions
        {
            TargetDirectory = targetRepo,
            Mode = ChkGitCommits.IsChecked == true ? RestoreMode.GitCommits : RestoreMode.WorkingTree,
            VerifyHashes = ChkVerifyHashes.IsChecked == true,
            ApplyDeletions = ChkApplyDeletions.IsChecked == true,
            DryRun = ChkDryRun.IsChecked == true,
            FromIndex = fromIndex,
            ToIndex = toIndex
        };

        TxtLog.Clear();
        Log("Starting decode operation...");
        SetLoading(true, "Decoding PNG file...");

        string payload = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".br");
        string zip = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
        string stagingDir = Path.Combine(Path.GetTempPath(), "GitPngRestore_" + Guid.NewGuid().ToString("N"));

        try
        {
            RestoreReport report = await Task.Run(() =>
            {
                long payloadLength = PngNoiseEncoder.DecodePayloadToFile(pngPath, payload);
                LogFromWorker($"Recovered {payloadLength:N0} compressed bytes from PNG.");

                CompressionService.DecompressBrotliToZip(payload, zip);
                CompressionService.ExtractZip(zip, stagingDir);
                LogFromWorker("Archive extracted.");

                GitPngManifest manifest = ManifestService.ReadManifest(stagingDir);
                if (manifest.Commits.Count > 0)
                    LogFromWorker($"Archive contains {manifest.Commits.Count} commit(s) (valid indexes 0..{manifest.Commits.Count - 1}).");

                return RestoreService.Restore(manifest, stagingDir, options, LogFromWorker);
            });

            Log($"Commits applied: {report.CommitsApplied}, files written: {report.FilesWritten}, deleted: {report.FilesDeleted}, skipped: {report.FilesSkipped}.");

            if (report.TreeMismatches.Count > 0)
                Log($"WARNING: {report.TreeMismatches.Count} commit(s) did not reproduce the archived tree hash.");

            if (report.DryRun)
                MessageBox.Show("Dry run completed. Nothing was written.", "Dry Run", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show("Decode process completed successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Log($"ERROR: {ex.Message}");
            ShowError($"Error during decode: {ex.Message}");
        }
        finally
        {
            if (File.Exists(payload)) File.Delete(payload);
            if (File.Exists(zip)) File.Delete(zip);
            TryDeleteDirectory(stagingDir);
            SetLoading(false);
        }
    }

    #endregion

    #region Folder path picker

    private bool _folderPromptShown;
    private bool _folderDialogOpen;

    /// <summary>Opens the folder picker when an empty folder path box receives focus.</summary>
    private void FolderPathBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox textBox || _folderPromptShown || !string.IsNullOrWhiteSpace(textBox.Text))
            return;

        _folderPromptShown = true;

        // Defer so the TextBox finishes its focus transition before the modal dialog opens.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ShowFolderPicker(textBox)));
    }

    private void FolderPathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        // While the picker is open the TextBox loses focus; keep the prompt suppressed so
        // cancelling the dialog does not immediately reopen it.
        if (!_folderDialogOpen)
            _folderPromptShown = false;
    }

    private void ShowFolderPicker(TextBox textBox)
    {
        // Focus may have moved elsewhere while the dialog was being queued.
        if (!textBox.IsKeyboardFocusWithin || !string.IsNullOrWhiteSpace(textBox.Text))
        {
            _folderPromptShown = false;
            return;
        }

        _folderDialogOpen = true;
        try
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Select Folder",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };

            if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                textBox.Text = dialog.FolderName;
                textBox.CaretIndex = textBox.Text.Length;
            }
        }
        finally
        {
            _folderDialogOpen = false;
        }
    }

    #endregion

    #region UI helpers

    private void Log(string message)
    {
        TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n");
        TxtLog.ScrollToEnd();
    }

    private void LogFromWorker(string message) => Dispatcher.Invoke(() => Log(message));

    private static bool TryParseIndex(string text, out int value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
    }

    private static bool TryParseOptionalIndex(string text, out int? value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = null;
            return true;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed >= 0)
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // best effort cleanup
        }
    }

    private static void ShowError(string message) =>
        MessageBox.Show(message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>Controls the visibility of the loading overlay and disables interaction while busy.</summary>
    private void SetLoading(bool isLoading, string message = "Loading...")
    {
        if (FindName("LoadingOverlay") is FrameworkElement loadingOverlay)
            loadingOverlay.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;

        if (FindName("TxtLoadingMessage") is System.Windows.Controls.TextBlock txtMessage)
            txtMessage.Text = message;

        BtnLoadCommits.IsEnabled = !isLoading;
        BtnProcessEncode.IsEnabled = !isLoading;
        BtnProcessDecode.IsEnabled = !isLoading;
    }

    #endregion
}
