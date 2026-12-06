using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GeminiOcrGui
{
	public class MainForm : Form
	{
		private TextBox txtApiKey = null!;
		private TextBox txtImageFolder = null!;
		private TextBox txtOutputFile = null!;
		private NumericUpDown numWaitMs = null!;
		private NumericUpDown numTargetMb = null!;
		private NumericUpDown numMaxImages = null!;
		private NumericUpDown numPenWidth = null!;
		private NumericUpDown numLinesPerPage = null!;
		private NumericUpDown numCharsPerLine = null!;
		private NumericUpDown numMinFillRate = null!;
		private Label lblCalcThreshold = null!;
		private CheckBox chkShowPreview = null!;
		private Button btnMergeOnly = null!;
		private Button btnCheckMissing = null!;
		private Button btnStart = null!;
		private Button btnStop = null!;
		private ProgressBar progressBar = null!;
		private Label lblStatus = null!;
		private TextBox txtLog = null!;

		private PreviewForm? _previewForm;
		private CancellationTokenSource? _cts;
		private readonly ChunkMergerAndChecker _mergerAndChecker;

		public MainForm()
		{
			_mergerAndChecker = new ChunkMergerAndChecker(Log);
			InitializeUI();
			ApplySettings(AppSettings.Load());
			UpdateThresholdLabel();
			this.FormClosing += (s, e) => CollectCurrentSettings().Save();
		}

		private void InitializeUI()
		{
			this.Text = "Gemini 小説一括OCRツール (分割出力・再結合 / 組版別抜け検知対応)";
			this.Size = new Size(730, 700);
			this.StartPosition = FormStartPosition.CenterScreen;
			this.FormBorderStyle = FormBorderStyle.FixedSingle;
			this.MaximizeBox = false;

			int y = 18;

			AddLabel("Gemini API キー\n(1行に1つ複数可):", 20, y, 125, 36);
			txtApiKey = new TextBox
			{
				Left = 150,
				Top = y - 3,
				Width = 540,
				Height = 60,
				Multiline = true,
				ScrollBars = ScrollBars.Vertical
			};
			this.Controls.Add(txtApiKey);
			y += 74;

			AddLabel("画像フォルダ:", 20, y);
			txtImageFolder = new TextBox { Left = 150, Top = y - 3, Width = 450, Text = Path.Combine(Environment.CurrentDirectory, "images") };
			var btnBrowseFolder = new Button { Left = 610, Top = y - 4, Width = 80, Height = 26, Text = "参照..." };
			btnBrowseFolder.Click += (s, e) =>
			{
				using var fbd = new FolderBrowserDialog();
				if (fbd.ShowDialog() == DialogResult.OK)
				{
					txtImageFolder.Text = fbd.SelectedPath;
					if (string.IsNullOrWhiteSpace(txtOutputFile.Text))
						txtOutputFile.Text = Path.Combine(fbd.SelectedPath, "all_text.txt");
				}
			};
			this.Controls.Add(txtImageFolder);
			this.Controls.Add(btnBrowseFolder);
			y += 36;

			AddLabel("出力テキスト:", 20, y);
			txtOutputFile = new TextBox { Left = 150, Top = y - 3, Width = 450, Text = Path.Combine(Environment.CurrentDirectory, "all_text.txt") };
			var btnBrowseFile = new Button { Left = 610, Top = y - 4, Width = 80, Height = 26, Text = "保存先..." };
			btnBrowseFile.Click += (s, e) =>
			{
				using var sfd = new SaveFileDialog { Filter = "テキストファイル (*.txt)|*.txt", FileName = "all_text.txt" };
				if (sfd.ShowDialog() == DialogResult.OK) txtOutputFile.Text = sfd.FileName;
			};
			this.Controls.Add(txtOutputFile);
			this.Controls.Add(btnBrowseFile);
			y += 36;

			AddLabel("待機時間 (ms):", 20, y, 105);
			numWaitMs = new NumericUpDown { Left = 125, Top = y - 3, Width = 75, Minimum = 200, Maximum = 60000, Value = 4000, Increment = 500 };
			this.Controls.Add(numWaitMs);

			AddLabel("結合上限 (MB):", 215, y, 95);
			numTargetMb = new NumericUpDown { Left = 310, Top = y - 3, Width = 60, DecimalPlaces = 1, Minimum = 0.5m, Maximum = 5.0m, Value = 2.0m, Increment = 0.5m };
			this.Controls.Add(numTargetMb);

			AddLabel("最大結合枚数:", 385, y, 90);
			numMaxImages = new NumericUpDown { Left = 475, Top = y - 3, Width = 55, Minimum = 1, Maximum = 15, Value = 4, Increment = 1 };
			this.Controls.Add(numMaxImages);

			AddLabel("赤線太さ (px):", 545, y, 90);
			numPenWidth = new NumericUpDown { Left = 635, Top = y - 3, Width = 55, Minimum = 0, Maximum = 15, Value = 4, Increment = 1 };
			this.Controls.Add(numPenWidth);
			y += 36;

			AddLabel("組版設定 行数/頁:", 20, y, 105);
			numLinesPerPage = new NumericUpDown { Left = 125, Top = y - 3, Width = 55, Minimum = 1, Maximum = 50, Value = 10, Increment = 1 };
			numLinesPerPage.ValueChanged += (s, e) => UpdateThresholdLabel();
			this.Controls.Add(numLinesPerPage);

			AddLabel("字数/行:", 195, y, 55);
			numCharsPerLine = new NumericUpDown { Left = 250, Top = y - 3, Width = 55, Minimum = 1, Maximum = 100, Value = 28, Increment = 1 };
			numCharsPerLine.ValueChanged += (s, e) => UpdateThresholdLabel();
			this.Controls.Add(numCharsPerLine);

			AddLabel("最低充填率 (%):", 320, y, 95);
			numMinFillRate = new NumericUpDown { Left = 415, Top = y - 3, Width = 55, Minimum = 5, Maximum = 100, Value = 45, Increment = 5 };
			numMinFillRate.ValueChanged += (s, e) => UpdateThresholdLabel();
			this.Controls.Add(numMinFillRate);

			lblCalcThreshold = new Label
			{
				Left = 485,
				Top = y,
				Width = 205,
				Height = 23,
				ForeColor = Color.DarkBlue,
				Font = new Font(this.Font, FontStyle.Bold),
				Text = "→ 閾値: 126 字/頁"
			};
			this.Controls.Add(lblCalcThreshold);
			y += 38;

			chkShowPreview = new CheckBox
			{
				Left = 20,
				Top = y + 2,
				Width = 215,
				Text = "送信画像をプレビュー表示",
				Checked = true
			};
			this.Controls.Add(chkShowPreview);

			btnMergeOnly = new Button { Left = 240, Top = y - 4, Width = 105, Height = 30, Text = "再結合のみ" };
			btnMergeOnly.Click += (s, e) =>
			{
				string imgDir = txtImageFolder.Text.Trim();
				string outFile = txtOutputFile.Text.Trim();
				if (!Directory.Exists(imgDir))
				{
					MessageBox.Show("画像フォルダが見つかりません。", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
					return;
				}
				var allImages = ChunkMergerAndChecker.GetSortedImagePaths(imgDir);
				_mergerAndChecker.MergeChunksToOutput(allImages, outFile);
				_mergerAndChecker.RunMissingCheckReport(outFile, GetMinCharsPerPageThreshold(), showMessageBox: true);
			};
			this.Controls.Add(btnMergeOnly);

			btnCheckMissing = new Button { Left = 350, Top = y - 4, Width = 115, Height = 30, Text = "抜けチェック" };
			btnCheckMissing.Click += (s, e) =>
				_mergerAndChecker.RunMissingCheckReport(txtOutputFile.Text.Trim(), GetMinCharsPerPageThreshold(), showMessageBox: true);
			this.Controls.Add(btnCheckMissing);

			btnStart = new Button { Left = 470, Top = y - 4, Width = 120, Height = 30, Text = "開始 / 再開", BackColor = Color.LightSkyBlue };
			btnStart.Click += BtnStart_Click;
			this.Controls.Add(btnStart);

			btnStop = new Button { Left = 595, Top = y - 4, Width = 95, Height = 30, Text = "中断", Enabled = false };
			btnStop.Click += (s, e) =>
			{
				_cts?.Cancel();
				btnStop.Enabled = false;
				Log("中断リクエストを受け付けました。現在のバッチ完了後に停止します...");
			};
			this.Controls.Add(btnStop);
			y += 42;

			lblStatus = new Label { Left = 20, Top = y, Width = 670, Text = "待機中" };
			this.Controls.Add(lblStatus);
			y += 22;

			progressBar = new ProgressBar { Left = 20, Top = y, Width = 670, Height = 24 };
			this.Controls.Add(progressBar);
			y += 34;

			txtLog = new TextBox
			{
				Left = 20,
				Top = y,
				Width = 670,
				Height = 280,
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				ReadOnly = true,
				BackColor = Color.White
			};
			this.Controls.Add(txtLog);
		}

		private void AddLabel(string text, int x, int y, int width = 125, int height = 23)
		{
			this.Controls.Add(new Label { Left = x, Top = y, Width = width, Height = height, Text = text });
		}

		private void Log(string message)
		{
			if (txtLog.InvokeRequired)
			{
				txtLog.Invoke(() => Log(message));
				return;
			}
			txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
		}

		private int GetMinCharsPerPageThreshold()
		{
			double maxChars = (double)numLinesPerPage.Value * (double)numCharsPerLine.Value;
			double rate = (double)numMinFillRate.Value / 100.0;
			return Math.Max(1, (int)Math.Round(maxChars * rate));
		}

		private void UpdateThresholdLabel()
		{
			int maxChars = (int)(numLinesPerPage.Value * numCharsPerLine.Value);
			int threshold = GetMinCharsPerPageThreshold();
			lblCalcThreshold.Text = $"→ 閾値: {threshold} 字/頁 (満杯{maxChars}字)";
		}

		private void ApplySettings(AppSettings s)
		{
			txtApiKey.Text = s.ApiKey;
			if (!string.IsNullOrWhiteSpace(s.ImageFolder)) txtImageFolder.Text = s.ImageFolder;
			if (!string.IsNullOrWhiteSpace(s.OutputFile)) txtOutputFile.Text = s.OutputFile;
			if (s.WaitMs >= numWaitMs.Minimum && s.WaitMs <= numWaitMs.Maximum) numWaitMs.Value = s.WaitMs;
			if (s.TargetMb >= numTargetMb.Minimum && s.TargetMb <= numTargetMb.Maximum) numTargetMb.Value = s.TargetMb;
			if (s.MaxImages >= numMaxImages.Minimum && s.MaxImages <= numMaxImages.Maximum) numMaxImages.Value = s.MaxImages;
			if (s.PenWidth >= numPenWidth.Minimum && s.PenWidth <= numPenWidth.Maximum) numPenWidth.Value = s.PenWidth;
			if (s.LinesPerPage >= numLinesPerPage.Minimum && s.LinesPerPage <= numLinesPerPage.Maximum) numLinesPerPage.Value = s.LinesPerPage;
			if (s.CharsPerLine >= numCharsPerLine.Minimum && s.CharsPerLine <= numCharsPerLine.Maximum) numCharsPerLine.Value = s.CharsPerLine;
			if (s.MinFillRate >= numMinFillRate.Minimum && s.MinFillRate <= numMinFillRate.Maximum) numMinFillRate.Value = s.MinFillRate;
			chkShowPreview.Checked = s.ShowPreview;
		}

		private AppSettings CollectCurrentSettings() => new()
		{
			ApiKey = txtApiKey.Text.Trim(),
			ImageFolder = txtImageFolder.Text.Trim(),
			OutputFile = txtOutputFile.Text.Trim(),
			WaitMs = numWaitMs.Value,
			TargetMb = numTargetMb.Value,
			MaxImages = numMaxImages.Value,
			PenWidth = numPenWidth.Value,
			LinesPerPage = numLinesPerPage.Value,
			CharsPerLine = numCharsPerLine.Value,
			MinFillRate = numMinFillRate.Value,
			ShowPreview = chkShowPreview.Checked
		};
		private void SetUiRunningState(bool isRunning)
		{
			txtApiKey.Enabled = !isRunning;
			txtImageFolder.Enabled = !isRunning;
			txtOutputFile.Enabled = !isRunning;
			numWaitMs.Enabled = !isRunning;
			numTargetMb.Enabled = !isRunning;
			numMaxImages.Enabled = !isRunning;
			numPenWidth.Enabled = !isRunning;
			numLinesPerPage.Enabled = !isRunning;
			numCharsPerLine.Enabled = !isRunning;
			numMinFillRate.Enabled = !isRunning;
			btnMergeOnly.Enabled = !isRunning;
			btnCheckMissing.Enabled = !isRunning;
			btnStart.Enabled = !isRunning;
			btnStop.Enabled = isRunning;
		}
		private async void BtnStart_Click(object? sender, EventArgs e)
		{
			var apiKeys = txtApiKey.Text
			.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
			.Select(k => k.Trim())
			.Where(k => !string.IsNullOrEmpty(k))
			.Distinct()
			.ToList();
			if (apiKeys.Count == 0)
			{
				MessageBox.Show("APIキーを1つ以上入力してください（複数ある場合は改行して入力）。", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}
			var settings = CollectCurrentSettings();
			if (!Directory.Exists(settings.ImageFolder))
			{
				MessageBox.Show("指定された画像フォルダが見つかりません。", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}
			settings.Save();
			SetUiRunningState(true);
			_cts = new CancellationTokenSource();
			try
			{
				await RunBatchOcrAsync(apiKeys, settings, GetMinCharsPerPageThreshold(), _cts.Token);
			}
			catch (OperationCanceledException)
			{
				Log("処理を中断しました。次回「開始 / 再開」を押すと未処理分から再開します。");
				lblStatus.Text = "中断しました";
			}
			catch (Exception ex)
			{
				Log($"予期せぬエラー: {ex.Message}");
				MessageBox.Show($"エラーが発生しました:\n{ex.Message}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			finally
			{
				SetUiRunningState(false);
				_cts?.Dispose();
				_cts = null;
			}
		}
		private async Task RunBatchOcrAsync(
		List<string> apiKeys,
		AppSettings settings,
		int minCharsPerPage,
		CancellationToken token)
		{
			var allImagePaths = ChunkMergerAndChecker.GetSortedImagePaths(settings.ImageFolder);
			if (allImagePaths.Length == 0)
			{
				Log("画像が見つかりませんでした。");
				return;
			}
			string chunksDir = ChunkMergerAndChecker.GetChunksDirectory(settings.OutputFile);
			Directory.CreateDirectory(chunksDir);
			var (completedIndices, _) = ChunkMergerAndChecker.ScanExistingChunks(allImagePaths, chunksDir);
			progressBar.Maximum = allImagePaths.Length;
			progressBar.Value = Math.Min(completedIndices.Count, allImagePaths.Length);
			var pendingItems = new List<(int AllIndex, string Path)>();
			for (int i = 0; i < allImagePaths.Length; i++)
			{
				if (!completedIndices.Contains(i))
					pendingItems.Add((i, allImagePaths[i]));
			}
			Log($"分割出力フォルダ: {chunksDir}");
			Log($"読み飛ばし判定閾値: {minCharsPerPage} 文字/頁（{settings.LinesPerPage}行 × {settings.CharsPerLine}字 × {settings.MinFillRate}%）");
			Log($"全 {allImagePaths.Length} 枚中、{completedIndices.Count} 枚が分割保存済み（残り {pendingItems.Count} 枚）。");
			if (pendingItems.Count == 0)
			{
				lblStatus.Text = "すべての画像がOCR済みです。結合処理を実行します...";
				_mergerAndChecker.MergeChunksToOutput(allImagePaths, settings.OutputFile);
				_mergerAndChecker.RunMissingCheckReport(settings.OutputFile, minCharsPerPage, showMessageBox: true);
				return;
			}
			using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
			var apiClient = new GeminiApiClient(httpClient, Log);
			int currentKeyIndex = 0;
			while (currentKeyIndex < apiKeys.Count)
			{
				token.ThrowIfCancellationRequested();
				Log($"APIキー [{currentKeyIndex + 1}/{apiKeys.Count}] の有効性をチェック中...");
				var (isOk, msg) = await apiClient.CheckApiLimitAsync(apiKeys[currentKeyIndex], token);
				Log($"  -> {msg}");
				if (isOk) break;
				currentKeyIndex++;
			}
			if (currentKeyIndex >= apiKeys.Count)
			{
				Log("登録されているすべてのAPIキーが上限に達しているか無効です。処理を終了します。");
				MessageBox.Show("すべてのAPIキーが上限に達しています。", "制限到達", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}
			int waitMs = (int)settings.WaitMs;
			long targetBytes = (long)((double)settings.TargetMb * 1024 * 1024);
			int maxImagesPerBatch = (int)settings.MaxImages;
			float penWidth = (float)settings.PenWidth;
			int index = 0;
			int singlePageFallbackCount = 0;
			int singlePageRetryCount = 0;
			while (index < pendingItems.Count)
			{
				token.ThrowIfCancellationRequested();
				int effectiveMaxImages = singlePageFallbackCount > 0 ? 1 : maxImagesPerBatch;
				var (combinedJpegBytes, includedPaths) = ImageBatchProcessor.BuildCombinedImageBatch(
				pendingItems, index, targetBytes, effectiveMaxImages, penWidth);
				string firstFile = Path.GetFileName(includedPaths.First());
				string lastFile = Path.GetFileName(includedPaths.Last());
				double sizeMb = combinedJpegBytes.Length / (1024.0 * 1024.0);
				string modeLabel = singlePageFallbackCount > 0 ? "[個別救出" : "[バッチ送信";
				lblStatus.Text = $"処理中 [キー {currentKeyIndex + 1}/{apiKeys.Count}] ({completedIndices.Count + includedPaths.Count} / {allImagePaths.Length}): {firstFile} ～ {lastFile}";
				Log($"{modeLabel} / キー{currentKeyIndex + 1}] {firstFile} ～ {lastFile} ({includedPaths.Count}枚 / {sizeMb:F2} MB) を送信中...");
				if (chkShowPreview.Checked)
				{
					if (_previewForm == null || _previewForm.IsDisposed)
						_previewForm = new PreviewForm();
					_previewForm.UpdateImage(combinedJpegBytes, $"{firstFile} ～ {lastFile} ({includedPaths.Count}枚 / {sizeMb:F2} MB)");
				}
				var (extractedText, isDailyLimit) = await apiClient.ExtractTextWithRetryAsync(
				apiKeys[currentKeyIndex], combinedJpegBytes, "image/jpeg", token);
				if (isDailyLimit)
				{
					Log($"[キー切替] キー {currentKeyIndex + 1} が1日上限に達しました。次のキーへ切り替えます...");
					currentKeyIndex++;
					if (currentKeyIndex >= apiKeys.Count)
					{
						Log("すべてのAPIキーが上限に達したため、処理を安全に停止しました。");
						_mergerAndChecker.MergeChunksToOutput(allImagePaths, settings.OutputFile);
						MessageBox.Show("すべてのAPIキーが本日の上限に達しました。\n現時点までに取得した分割ファイルは結合済みです。", "上限到達", MessageBoxButtons.OK, MessageBoxIcon.Information);
						return;
					}
					continue;
				}
				if (extractedText != null)
				{
					string rawTrimmed = extractedText.Trim('\r', '\n');
					int charCount = rawTrimmed.Replace("\r", "").Replace("\n", "").Replace("　", "").Length;
					int illustrationCount = Regex.Matches(rawTrimmed, "［＃挿絵］").Count;
					int expectedTextPages = Math.Max(0, includedPaths.Count - illustrationCount);
					int expectedMinChars = expectedTextPages * minCharsPerPage;
					if (expectedTextPages > 0 && charCount < expectedMinChars)
					{
						if (includedPaths.Count > 1)
						{
							Log($"  [⚠️読み飛ばし検知] {firstFile} ～ {lastFile} が {charCount}文字（期待値 {expectedMinChars}文字以上）しかありません。1枚ずつ個別送信に切り替えてやり直します...");
							singlePageFallbackCount = includedPaths.Count;
							singlePageRetryCount = 0;
							await Task.Delay(waitMs, token);
							continue;
						}
						else if (singlePageRetryCount < 1)
						{
							Log($"  [⚠️再確認] {firstFile} の文字数が少ないため（{charCount}文字 / 閾値 {expectedMinChars}文字）、念のため1回再送信します...");
							singlePageRetryCount++;
							await Task.Delay(waitMs, token);
							continue;
						}
					}
					string chunkPath = ChunkMergerAndChecker.GetChunkFilePath(chunksDir, firstFile, lastFile);
					await File.WriteAllTextAsync(chunkPath, rawTrimmed, new UTF8Encoding(false), token);
					for (int k = 0; k < includedPaths.Count; k++)
						completedIndices.Add(pendingItems[index + k].AllIndex);
					index += includedPaths.Count;
					if (singlePageFallbackCount > 0)
					{
						singlePageFallbackCount--;
						singlePageRetryCount = 0;
					}
					Log($"  -> 分割保存完了: {Path.GetFileName(chunkPath)} ({includedPaths.Count}枚 / {charCount}文字)");
				}
				else
				{
					index += includedPaths.Count;
					Log($"  -> バッチ失敗 ({firstFile} ～ {lastFile}) ※分割ファイル未作成のため次回再開時に自動再試行されます");
				}
				progressBar.Value = Math.Min(completedIndices.Count, allImagePaths.Length);
				if (index < pendingItems.Count)
					await Task.Delay(waitMs, token);
			}
			lblStatus.Text = "OCR完了。分割ファイルを結合しています...";
			Log("=== すべての画像のOCRが完了しました。分割ファイルを結合します ===");
			_mergerAndChecker.MergeChunksToOutput(allImagePaths, settings.OutputFile);
			lblStatus.Text = "すべての処理と結合が完了しました！";
			_mergerAndChecker.RunMissingCheckReport(settings.OutputFile, minCharsPerPage, showMessageBox: true);
		}
	}
}