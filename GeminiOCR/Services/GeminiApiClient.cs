using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GeminiOcrGui
{
	public class GeminiApiClient
	{
		private const string ModelName = "gemini-3.5-flash-lite";
		private readonly HttpClient _httpClient;
		private readonly Action<string> _logger;

		private const string Prompt = @"
あなたは日本の商業ライトノベル・小説の組版および青空文庫形式の入力に精通した高精度な書籍OCRアシスタントです。
提供された画像は、縦書き小説の複数ページを「右から左」の順番に横並びに連結したものです。
一番右のページから左のページに向かって順番に、すべてのページの本文テキストを正確に書き起こしてください。

【厳守するルール】
1. **ルビ（ふりがな）と傍点の青空文庫形式への変換**：
   - 本文中の漢字や語句にルビ（ふりがな）が振られている場合は、必ず青空文庫形式の **`｜親文字《ルビ》`** の形式で出力してください（親文字が漢字のみの場合でも、範囲を明確にするため必ず先頭に `｜` を付けてください）。
   - 文字の横に「・」や「﹅」などの傍点（強調の点）が打たれている場合は、ルビ（`《》`）にはせず、必ず **`［＃傍点］対象文字［＃傍点終わり］`** で囲んでください。
   - ルビや傍点が振られていない通常の文字には、記号を付けないでください。
2. **段落の字下げ（行頭下げ）の徹底**：
   - 各ページの上部には、そのページ内で最も高い位置（基準線・天）を示す**赤い水平ガイドライン**が引かれています。
   - この**赤い線に最初の文字が触れていない（1文字分下に隙間が空いている）場合**には、必ず行頭に**全角スペース（　）を1つ**入れてください。
   - 赤い線のすぐ下（触れる位置）から始まっている行には、スペースを入れないでください。
   - 会話文の「『（の行頭には、全角スペースを入れないでください。
   - 会話文の」』）で行末が終わっている場合、その次の行は（会話文の「『（や記号で始まる場合を除き）必ず行頭に全角スペースを入れてください。
3. **不要要素の除外と挿絵ページの記録**：
   - ページ番号や柱（ヘッダー・フッターのタイトル表記）は除外してください。
   - 本文のテキストがほとんどなく、イラスト（挿絵）のみが描かれているページが含まれている場合は、その位置に **`［＃挿絵］`** と1行だけ出力してください。
4. **レイアウトと記号の維持**：
   - 通常の段落の切り替わりや会話文の前後には、絶対に空行（1行あけ）を入れないでください。空行を入れるのは「◆」などのシーン切り替え記号、見出し、および挿絵の前後のみにしてください。
   - 章タイトルや話数タイトル（例：「第282話　キューブの設定」「プロローグ」「エピローグ」「第一章」など、本文より大きな文字で独立している見出し）は、青空文庫の中見出しタグ **`［＃中見出し］見出しテキスト［＃中見出し終わり］`** で囲んで出力してください。
   - ページの切り替わり部分で文章が途中になっている場合は、余計な改行や区切り線を入れず、一文が自然につながるように出力してください。
5. **純粋なテキストのみ出力**：
   - 挨拶や解説、マークダウンの装飾（```など）は一切含めず、抽出した本文のテキストのみを出力してください。
   - **完全書き起こしの徹底**：途中で文章を省略・要約・打ち切りにすることは厳禁です。結合されたすべてのページの、一番右の行から一番左の行の最後の1文字まで、1文字も漏らさず完全に書き起こしてください。
";

		public GeminiApiClient(HttpClient httpClient, Action<string> logger)
		{
			_httpClient = httpClient;
			_logger = logger;
		}

		public async Task<(bool IsAvailable, string Message)> CheckApiLimitAsync(string apiKey, CancellationToken token)
		{
			string host = "generativelanguage." + "googleapis.com";
			string endpoint = $"https://{host}/v1beta/models/{ModelName}:generateContent?key={apiKey}";
			var testBody = new
			{
				contents = new[] { new { parts = new[] { new { text = "1" } } } },
				generationConfig = new { maxOutputTokens = 1 }
			};
			string json = JsonSerializer.Serialize(testBody);
			using var content = new StringContent(json, Encoding.UTF8, "application/json");
			using var ctsTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
			ctsTimeout.CancelAfter(TimeSpan.FromSeconds(15));

			try
			{
				using var response = await _httpClient.PostAsync(endpoint, content, ctsTimeout.Token);
				string resText = await response.Content.ReadAsStringAsync(ctsTimeout.Token);

				if (response.IsSuccessStatusCode)
					return (true, "API接続テスト成功：制限はかかっていません。");

				if (response.StatusCode == HttpStatusCode.TooManyRequests)
				{
					if (resText.Contains("PerDay") || resText.Contains("daily"))
						return (false, "【制限中】1日あたりの無料枠上限（RPD）に達しています。");
					return (false, "【一時制限】1分あたりのリクエスト制限（RPM/TPM）に達しています。");
				}
				return (false, $"APIエラー ({(int)response.StatusCode})");
			}
			catch (OperationCanceledException) when (!token.IsCancellationRequested)
			{
				return (false, "通信テストタイムアウト (15秒)");
			}
			catch (Exception ex)
			{
				return (false, $"通信テスト失敗: {ex.Message}");
			}
		}

		public async Task<(string? Text, bool IsDailyLimit)> ExtractTextWithRetryAsync(
			string apiKey,
			byte[] imageBytes,
			string mimeType,
			CancellationToken token)
		{
			string host = "generativelanguage." + "googleapis.com";
			string endpoint = $"https://{host}/v1beta/models/{ModelName}:generateContent?key={apiKey}";
			string base64Image = Convert.ToBase64String(imageBytes);

			var requestBody = new
			{
				contents = new[]
				{
					new
					{
						parts = new object[]
						{
							new { text = Prompt },
							new { inline_data = new { mime_type = mimeType, data = base64Image } }
						}
					}
				},
				generationConfig = new { temperature = 0.0 }
			};

			string jsonPayload = JsonSerializer.Serialize(requestBody);
			int maxRetries = 5;
			int retryDelayMs = 10000;

			for (int attempt = 1; attempt <= maxRetries; attempt++)
			{
				token.ThrowIfCancellationRequested();
				try
				{
					using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
					using HttpResponseMessage response = await _httpClient.PostAsync(endpoint, content, token);
					string responseJson = await response.Content.ReadAsStringAsync(token);

					if (response.IsSuccessStatusCode)
					{
						using JsonDocument doc = JsonDocument.Parse(responseJson);
						string? text = doc.RootElement
							.GetProperty("candidates")[0]
							.GetProperty("content")
							.GetProperty("parts")[0]
							.GetProperty("text")
							.GetString();
						return (text, false);
					}

					if (response.StatusCode == HttpStatusCode.TooManyRequests)
					{
						if (responseJson.Contains("PerDay") || responseJson.Contains("daily"))
							return (null, true);

						_logger($"  [警告] 一時的なレート制限 (429)。{retryDelayMs / 1000}秒後にリトライします ({attempt}/{maxRetries})...");
						await Task.Delay(retryDelayMs, token);
						retryDelayMs *= 2;
						continue;
					}

					if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
					{
						_logger($"  [警告] サーバー一時過負荷 (503)。{retryDelayMs / 1000}秒後にリトライします ({attempt}/{maxRetries})...");
						await Task.Delay(retryDelayMs, token);
						retryDelayMs *= 2;
						continue;
					}

					_logger($"  [エラー] HTTP {(int)response.StatusCode}: {responseJson}");
					return (null, false);
				}
				catch (OperationCanceledException)
				{
					throw;
				}
				catch (Exception ex)
				{
					_logger($"  [通信エラー] {ex.Message}。{retryDelayMs / 1000}秒後にリトライします ({attempt}/{maxRetries})...");
					await Task.Delay(retryDelayMs, token);
					retryDelayMs *= 2;
				}
			}

			_logger("  [失敗] 最大リトライ回数に達しました。");
			return (null, false);
		}
	}
}

