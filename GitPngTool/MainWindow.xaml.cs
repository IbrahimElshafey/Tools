using GitPngTool.Models;
using GitPngTool.Services;
using Microsoft.Win32;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace GitPngTool;

/// <summary>
/// Thin UI layer. All real work lives in the Services namespace so it is easy to
/// test and extend (encode pipeline: Git -> ZIP -> Brotli -> PNG, and the reverse).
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
            TxtCommitsHeader.Text = $"Latest {commitCount} Commits (selected commit starts the exported commit series):";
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

    private async void BtnProcessEncode_Click(object sender, RoutedEventArgs e)
    {
        string repoPath = TxtRepoPath.Text.Trim();
        if (DgCommits.SelectedItem is not CommitItem selectedCommit)
        {
            MessageBox.Show("Please select a commit first.", "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetLoading(true, "Exporting commit series...");

        try
        {
            // Pack the whole commit range into a single PNG as one ordered patch series.
            string outputPng = Path.Combine(repoPath, $"git_change_{Random.Shared.Next(100000, 1000000)}.png");
            string startCommit = string.IsNullOrWhiteSpace(selectedCommit.FullHash) ? selectedCommit.Hash : selectedCommit.FullHash;
            EncodeResult result = await EncodeService.EncodeToPngAsync(repoPath, startCommit, outputPng, "HEAD", SetLoadingMessage);

            MessageBox.Show(
                $"Success! Packed {result.Manifest.Commits.Count} commit(s) into a single PNG:\n{outputPng}",
                "Completed",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError($"Error processing encode: {ex.Message}");
        }
        finally
        {
            SetLoading(false);
        }
    }

    #endregion

    #region Decode (PNG -> Repo)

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

        if (!Directory.Exists(targetRepo) || !File.Exists(pngPath))
        {
            ShowError("Please ensure both target repo path and PNG path are valid.");
            return;
        }

        TxtLog.Clear();
        Log("Starting decode operation...");
        SetLoading(true, "Decoding PNG file...");

        try
        {
            var options = new ReplayOptions
            {
                NewBranchName = string.IsNullOrWhiteSpace(TxtBranchName.Text) ? null : TxtBranchName.Text.Trim(),
                PreserveAuthorDateAsCommitDate = ChkPreserveAuthorDate.IsChecked == true,
                UseThreeWayMerge = ChkThreeWayMerge.IsChecked == true
            };

            DecodeResult result = await DecodeService.DecodeFromPngAsync(pngPath, targetRepo, options, LogFromAnyThread);

            if (result.UsedCommitSeries)
            {
                if (result.Replay!.Success)
                {
                    Log($"Replayed {result.Replay.AppliedCommitCount} commit(s) in order.");
                    MessageBox.Show("Commit series applied successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    Log($"ERROR: {result.Replay.ErrorMessage}");
                    ShowError("The commit series could not be fully applied. Check the log for details.");
                }
            }
            else
            {
                Log("Legacy payload extracted successfully.");
                MessageBox.Show("Decode process completed successfully!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            Log($"ERROR: {ex.Message}");
            ShowError($"Error during decode: {ex.Message}");
        }
        finally
        {
            SetLoading(false);
        }
    }

    #endregion

    #region UI helpers

    private void Log(string message)
    {
        TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n");
        TxtLog.ScrollToEnd();
    }

    private void LogFromAnyThread(string message) => Dispatcher.Invoke(() => Log(message));

    private void SetLoadingMessage(string message) => Dispatcher.Invoke(() =>
    {
        if (FindName("TxtLoadingMessage") is System.Windows.Controls.TextBlock txtMessage)
            txtMessage.Text = message;
    });

    private static void ShowError(string message) =>
        MessageBox.Show(message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>
    /// Controls the visibility of a loading panel/popup in your XAML.
    /// Assumes XAML controls named LoadingOverlay (Grid/Canvas/Popup) and TxtLoadingMessage (TextBlock).
    /// </summary>
    private void SetLoading(bool isLoading, string message = "Loading...")
    {
        // If you have a loading grid or popup in MainWindow.xaml, configure it here:
        if (FindName("LoadingOverlay") is FrameworkElement loadingOverlay)
        {
            loadingOverlay.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        }

        if (FindName("TxtLoadingMessage") is System.Windows.Controls.TextBlock txtMessage)
        {
            txtMessage.Text = message;
        }

        // Disable primary interaction buttons during background work
        BtnLoadCommits.IsEnabled = !isLoading;
        BtnProcessEncode.IsEnabled = !isLoading;
        BtnProcessDecode.IsEnabled = !isLoading;
    }

    #endregion
}