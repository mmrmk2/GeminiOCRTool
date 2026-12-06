using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GeminiOcrGui
{
	public static class AozoraTextFormatter
	{
		private static readonly Regex HeadingRegex = new(
			@"^[　\s]*((第[0-9０-９一二三四五六七八九十百千]+[話章節幕回部])|(プロローグ|エピローグ|序章|終章|幕間|あとがき))([　\s]+.)?$");

		private static readonly Regex TatechuyokoRegex = new(
			@"(?<![0-9A-Za-z＃])([0-9]{2}|!\?|\?!|!!|\?\?)(?![0-9A-Za-z])");

		private static readonly char[] DividerSymbols = { '◆', '＊', '◇', '■', '□', '●', '○', '★', '☆' };
		private static readonly char[] EndChars = { '。', '！', '？', '」', '』', '）', '】', '◆', '＊' };
		private static readonly char[] NoIndentStartChars = { '　', ' ', '「', '『', '（', '【', '◆', '＊', '―', '…', '・' };

		public static string FixMissingIndent(string text, char prevBatchLastChar)
		{
			var rawLines = text.Replace("\r\n", "\n").Split('\n');
			var taggedLines = new List<string>();

			foreach (var raw in rawLines)
			{
				string trimmed = raw.Trim();
				if (trimmed == "［＃改ページ］") continue;

				bool isAlreadyMidHeading = trimmed.StartsWith("［＃中見出し］");
				bool isDetectedHeading = !trimmed.StartsWith("［＃") && trimmed.Length > 0 && trimmed.Length <= 40 && HeadingRegex.IsMatch(raw);

				if (isAlreadyMidHeading || isDetectedHeading)
				{
					string headingLine = isAlreadyMidHeading ? trimmed : $"［＃中見出し］{trimmed}［＃中見出し終わり］";
					while (taggedLines.Count > 0 && string.IsNullOrWhiteSpace(taggedLines[^1]))
						taggedLines.RemoveAt(taggedLines.Count - 1);

					taggedLines.Add("［＃改ページ］");
					taggedLines.Add("");
					taggedLines.Add(headingLine);
					taggedLines.Add("");
					continue;
				}

				string noSpaceTrimmed = trimmed.Replace("　", "").Replace(" ", "");
				if (noSpaceTrimmed.Length > 0 && noSpaceTrimmed.Length <= 10 && noSpaceTrimmed.All(c => DividerSymbols.Contains(c)))
				{
					while (taggedLines.Count > 0 && string.IsNullOrWhiteSpace(taggedLines[^1]))
						taggedLines.RemoveAt(taggedLines.Count - 1);

					taggedLines.Add("");
					taggedLines.Add($"［＃１８字下げ］{trimmed}");
					taggedLines.Add("");
					continue;
				}

				if (trimmed == "［＃挿絵］")
				{
					while (taggedLines.Count > 0 && string.IsNullOrWhiteSpace(taggedLines[^1]))
						taggedLines.RemoveAt(taggedLines.Count - 1);

					taggedLines.Add("");
					taggedLines.Add("［＃挿絵］");
					taggedLines.Add("");
					continue;
				}

				taggedLines.Add(raw);
			}

			var cleanedLines = CleanEmptyLines(taggedLines);

			char prevLineEndChar = prevBatchLastChar;
			for (int i = 0; i < cleanedLines.Count; i++)
			{
				string line = cleanedLines[i];
				if (string.IsNullOrWhiteSpace(line)) continue;

				string trimmedStart = line.TrimStart();
				if (trimmedStart.StartsWith("［＃改ページ］") ||
					trimmedStart.StartsWith("［＃中見出し］") ||
					trimmedStart.StartsWith("［＃１８字下げ］") ||
					trimmedStart.StartsWith("［＃挿絵］"))
				{
					prevLineEndChar = '。';
					continue;
				}

				char firstChar = line[0];
				if (prevLineEndChar != '\0' && EndChars.Contains(prevLineEndChar) && !NoIndentStartChars.Contains(firstChar))
				{
					cleanedLines[i] = "　" + line;
				}

				cleanedLines[i] = TatechuyokoRegex.Replace(cleanedLines[i], "［＃縦中横］$1［＃縦中横終わり］");

				string trimmed = cleanedLines[i].TrimEnd();
				if (trimmed.Length > 0)
					prevLineEndChar = trimmed[^1];
			}

			return string.Join(Environment.NewLine, cleanedLines);
		}

		private static List<string> CleanEmptyLines(List<string> taggedLines)
		{
			var cleanedLines = new List<string>();
			for (int i = 0; i < taggedLines.Count; i++)
			{
				string current = taggedLines[i];
				if (string.IsNullOrWhiteSpace(current))
				{
					string prevNonEmpty = cleanedLines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
					string nextNonEmpty = "";
					for (int j = i + 1; j < taggedLines.Count; j++)
					{
						if (!string.IsNullOrWhiteSpace(taggedLines[j]))
						{
							nextNonEmpty = taggedLines[j];
							break;
						}
					}

					if ((IsBlockSpecialLine(prevNonEmpty) || IsBlockSpecialLine(nextNonEmpty)) &&
						(cleanedLines.Count == 0 || !string.IsNullOrWhiteSpace(cleanedLines[^1])))
					{
						cleanedLines.Add("");
					}
					continue;
				}
				cleanedLines.Add(current);
			}
			return cleanedLines;
		}

		private static bool IsBlockSpecialLine(string s)
		{
			string t = s.Trim();
			if (t.Length == 0) return false;
			if (t.StartsWith("［＃傍点］") || t.StartsWith("［＃縦中横］")) return false;
			return DividerSymbols.Contains(t[0]) || t.StartsWith("［＃");
		}

		public static string DetermineSeparator(char prevLastChar, string nextText)
		{
			if (nextText.StartsWith("［＃１８字下げ］") || nextText.StartsWith("［＃挿絵］"))
				return Environment.NewLine + Environment.NewLine;

			if (nextText.StartsWith("［＃改ページ］") || nextText.StartsWith("［＃中見出し］"))
				return Environment.NewLine;

			char nextFirstChar = nextText[0];
			if (prevLastChar == '◆' || prevLastChar == '＊' || nextFirstChar == '◆' || nextFirstChar == '＊')
				return Environment.NewLine + Environment.NewLine;

			char[] sentenceEndChars = { '。', '！', '？', '」', '』', '）', '】', '…', '―' };
			char[] paragraphStartChars = { '　', '「', '『', '（', '【' };

			if (sentenceEndChars.Contains(prevLastChar) && paragraphStartChars.Contains(nextFirstChar))
				return Environment.NewLine;

			return "";
		}
	}
}
