using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace GeminiOcrGui
{
	public class ChunkMergerAndChecker
	{
		private readonly Action<string> _logger;

		public ChunkMergerAndChecker(Action<string> logger)
		{
			_logger = logger;
		}

		public static string[] GetSortedImagePaths(string imageFolder)
		{
			var extensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
			return Directory.GetFiles(imageFolder)
				.Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
				.OrderBy(f => f)
				.ToArray();
		}

		public static string GetChunksDirectory(string outputFile)
		{
			string dir = Path.GetDirectoryName(outputFile) ?? Environment.CurrentDirectory;
			string baseName = Path.GetFileNameWithoutExtension(outputFile);
			return Path.Combine(dir, $"{baseName}_chunks");
		}

		public static string GetChunkFilePath(string chunksDir, string firstFileName, string lastFileName)
		{
			return Path.Combine(chunksDir, $"{firstFileName}__{lastFileName}.txt");
		}

		public static (HashSet<int> CompletedIndices, List<(int StartIdx, int EndIdx, string ChunkPath)> Chunks) ScanExistingChunks(
			string[] allImagePaths,
			string chunksDir)
		{
			var completedIndices = new HashSet<int>();
			var chunks = new List<(int StartIdx, int EndIdx, string ChunkPath)>();

			if (!Directory.Exists(chunksDir))
				return (completedIndices, chunks);

			var nameToIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			for (int i = 0; i < allImagePaths.Length; i++)
				nameToIndex[Path.GetFileName(allImagePaths[i])] = i;

			foreach (var file in Directory.GetFiles(chunksDir, "*.txt").OrderBy(f => f))
			{
				string stem = Path.GetFileNameWithoutExtension(file);
				var parts = stem.Split(new[] { "__" }, StringSplitOptions.None);
				if (parts.Length == 2 &&
					nameToIndex.TryGetValue(parts[0], out int startIdx) &&
					nameToIndex.TryGetValue(parts[1], out int endIdx) &&
					startIdx <= endIdx)
				{
					chunks.Add((startIdx, endIdx, file));
					for (int idx = startIdx; idx <= endIdx; idx++)
						completedIndices.Add(idx);
				}
			}

			chunks = chunks.OrderBy(c => c.StartIdx).ThenBy(c => c.EndIdx).ToList();
			return (completedIndices, chunks);
		}

		public void MergeChunksToOutput(string[] allImagePaths, string outputFile)
		{
			string chunksDir = GetChunksDirectory(outputFile);
			string mapFile = outputFile + ".map.txt";

			if (!Directory.Exists(chunksDir))
			{
				_logger("分割ファイルフォルダが見つかりません。");
				return;
			}

			var (_, chunks) = ScanExistingChunks(allImagePaths, chunksDir);
			if (chunks.Count == 0)
			{
				_logger("結合対象の分割ファイルがまだありません。");
				return;
			}

			_logger($"分割ファイル {chunks.Count} 件を結合して {Path.GetFileName(outputFile)} を生成中...");

			var startIdxToChunk = chunks.ToDictionary(c => c.StartIdx, c => c);
			var coveredIndices = new HashSet<int>();
			foreach (var c in chunks)
			{
				for (int idx = c.StartIdx; idx <= c.EndIdx; idx++)
					coveredIndices.Add(idx);
			}

			char lastChar = '\0';
			int currentLineNumber = 1;

			using var writer = new StreamWriter(outputFile, append: false, new UTF8Encoding(false));
			using var mapWriter = new StreamWriter(mapFile, append: false, new UTF8Encoding(false));

			int imgIdx = 0;
			while (imgIdx < allImagePaths.Length)
			{
				if (startIdxToChunk.TryGetValue(imgIdx, out var chunk))
				{
					string firstFile = Path.GetFileName(allImagePaths[chunk.StartIdx]);
					string lastFile = Path.GetFileName(allImagePaths[chunk.EndIdx]);
					int pageCount = chunk.EndIdx - chunk.StartIdx + 1;

					string rawText = File.ReadAllText(chunk.ChunkPath, Encoding.UTF8);
					string fixedText = AozoraTextFormatter.FixMissingIndent(rawText, lastChar);
					string cleanText = fixedText.Trim('\r', '\n');
					int charCount = cleanText.Replace("\r", "").Replace("\n", "").Replace("　", "").Length;

					if (cleanText.Length > 0)
					{
						string separator = "";
						if (lastChar != '\0')
						{
							separator = AozoraTextFormatter.DetermineSeparator(lastChar, cleanText);
							writer.Write(separator);
							currentLineNumber += separator.Split('\n').Length - 1;
						}

						int startLine = currentLineNumber;
						writer.Write(cleanText);

						int addedNewLines = cleanText.Split('\n').Length - 1;
						int endLine = startLine + addedNewLines;
						currentLineNumber = endLine;

						mapWriter.WriteLine($"[行: {startLine,5} ～ {endLine,5}] {firstFile} ～ {lastFile} / {pageCount}枚 / {charCount}字");

						string trimmedEnd = cleanText.TrimEnd();
						if (trimmedEnd.Length > 0)
							lastChar = trimmedEnd[^1];
					}
					else
					{
						mapWriter.WriteLine($"[行: {currentLineNumber,5} ～ {currentLineNumber,5}] {firstFile} ～ {lastFile} / {pageCount}枚 / 0字");
					}

					imgIdx = chunk.EndIdx + 1;
				}
				else
				{
					int gapStart = imgIdx;
					while (imgIdx < allImagePaths.Length && !coveredIndices.Contains(imgIdx))
						imgIdx++;
					int gapEnd = imgIdx - 1;

					string firstFile = Path.GetFileName(allImagePaths[gapStart]);
					string lastFile = Path.GetFileName(allImagePaths[gapEnd]);

					if (lastChar != '\0')
					{
						writer.Write(Environment.NewLine);
						currentLineNumber += 1;
					}

					int errLine = currentLineNumber + 1;
					writer.Write($"{Environment.NewLine}[エラー: {firstFile} ～ {lastFile} の読み取りが未完了です]{Environment.NewLine}{Environment.NewLine}");
					currentLineNumber += 3;
					lastChar = '。';

					mapWriter.WriteLine($"[行: {errLine,5} ～ {errLine,5}] {firstFile} ～ {lastFile} / エラー");
				}
			}

			_logger($"結合完了: {outputFile}");
		}

		public void RunMissingCheckReport(string outputFile, int minCharsPerPage, bool showMessageBox)
		{
			if (!File.Exists(outputFile))
			{
				if (showMessageBox)
					MessageBox.Show("チェック対象の出力テキストファイルが見つかりません。", "情報", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			_logger("==========================================");
			_logger($"【抜け・スキャン失敗 自動チェックレポート】を開始します（基準: {minCharsPerPage}字/頁）...");

			string[] lines = File.ReadAllLines(outputFile, Encoding.UTF8);
			string mapFile = outputFile + ".map.txt";
			var issues = new List<string>();

			var mapEntries = new List<(int StartLine, int EndLine, string ImageRange)>();
			if (File.Exists(mapFile))
			{
				var mapRegex = new Regex(@"\[行:\s*(\d+)\s*～\s*(\d+)\]\s*(.+?)\s*/\s*(\d+)枚\s*/\s*(\d+)字");
				foreach (var mLine in File.ReadAllLines(mapFile, Encoding.UTF8))
				{
					if (mLine.Contains("/ エラー"))
					{
						issues.Add($"[OCR失敗] {mLine.Trim()}");
						continue;
					}

					var m = mapRegex.Match(mLine);
					if (m.Success)
					{
						int sLine = int.Parse(m.Groups[1].Value);
						int eLine = int.Parse(m.Groups[2].Value);
						string imgRange = m.Groups[3].Value;
						int pCount = int.Parse(m.Groups[4].Value);
						int cCount = int.Parse(m.Groups[5].Value);

						mapEntries.Add((sLine, eLine, imgRange));

						int illustCount = 0;
						for (int ln = Math.Max(0, sLine - 1); ln < Math.Min(lines.Length, eLine); ln++)
						{
							if (lines[ln].Contains("［＃挿絵］"))
								illustCount++;
						}

						int expectedTextPages = Math.Max(0, pCount - illustCount);
						int expectedMinChars = expectedTextPages * minCharsPerPage;

						if (expectedTextPages > 0 && cCount < expectedMinChars)
						{
							issues.Add($"[文字数極少] {sLine}～{eLine}行目 ({imgRange} / {pCount}枚で{cCount}字, 基準{expectedMinChars}字) → 読み飛ばし・白紙スキャンの疑い");
						}
					}
				}
			}

			string FindImageRangeByLine(int lineNumber)
			{
				var hit = mapEntries.FirstOrDefault(e => lineNumber >= e.StartLine && lineNumber <= e.EndLine);
				return !string.IsNullOrEmpty(hit.ImageRange) ? $"{hit.ImageRange} 付近" : "不明";
			}

			var episodeRegex = new Regex(@"［＃中見出し］[　\s]*第([0-9０-９]+)(話|章|節|幕|回|部)");
			int? prevNumber = null;
			string prevTitle = "";

			for (int i = 0; i < lines.Length; i++)
			{
				int currentLineNo = i + 1;
				string line = lines[i].Trim();

				var epMatch = episodeRegex.Match(line);
				if (epMatch.Success)
				{
					string numStr = epMatch.Groups[1].Value
						.Replace('０', '0').Replace('１', '1').Replace('２', '2').Replace('３', '3').Replace('４', '4')
						.Replace('５', '5').Replace('６', '6').Replace('７', '7').Replace('８', '8').Replace('９', '9');

					if (int.TryParse(numStr, out int currentNum))
					{
						string cleanTitle = line.Replace("［＃中見出し］", "").Replace("［＃中見出し終わり］", "");
						if (prevNumber.HasValue && currentNum != prevNumber.Value + 1)
						{
							string imgHint = FindImageRangeByLine(currentLineNo);
							issues.Add($"[話数飛び] {currentLineNo}行目付近: 「{prevTitle}」の次が「{cleanTitle}」になっています（元画像: {imgHint}）");
						}
						prevNumber = currentNum;
						prevTitle = cleanTitle;
					}
				}
			}

			foreach (var entry in mapEntries)
			{
				int boundaryIdx = entry.StartLine - 1;
				if (boundaryIdx > 0 && boundaryIdx < lines.Length)
				{
					string nextBody = lines[boundaryIdx];
					string prevBody = "";
					for (int p = boundaryIdx - 1; p >= 0; p--)
					{
						string trimmedPrev = lines[p].Trim();
						if (trimmedPrev.Length == 0) continue;

						bool isBlockTag = trimmedPrev.StartsWith("［＃") &&
										  !trimmedPrev.StartsWith("［＃傍点］") &&
										  !trimmedPrev.StartsWith("［＃縦中横］");
						if (!isBlockTag)
						{
							prevBody = lines[p].TrimEnd();
							break;
						}
					}

					if (prevBody.Length > 0 && nextBody.Length > 0)
					{
						char lastC = prevBody[^1];
						char firstC = nextBody[0];
						if (lastC == '、' && (firstC == '　' || firstC == '「' || firstC == '『'))
						{
							issues.Add($"[文章断絶の疑い] {entry.StartLine}行目 ({entry.ImageRange}) の直前で文が「、」のまま途切れています");
						}
					}
				}
			}

			if (issues.Count == 0)
			{
				_logger("✅ 異常や抜けは検出されませんでした！すべての話数と文字数が正常です。");
				_logger("==========================================");
				if (showMessageBox)
					MessageBox.Show("抜けチェック完了：異常やページ抜けの疑いは見つかりませんでした！", "チェック完了", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			else
			{
				_logger($"⚠️ {issues.Count} 件の確認が必要な箇所が見つかりました：");
				foreach (var issue in issues)
					_logger($"  ・{issue}");
				_logger("==========================================");
				if (showMessageBox)
				{
					string summary = string.Join("\n", issues.Take(15));
					if (issues.Count > 15) summary += $"\n...他 {issues.Count - 15} 件（詳細はログを確認してください）";
					MessageBox.Show($"スキャン漏れ・読み飛ばしの可能性がある箇所が {issues.Count} 件見つかりました：\n\n{summary}", "抜けチェック警告", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				}
			}
		}
	}
}