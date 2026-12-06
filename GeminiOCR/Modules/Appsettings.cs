using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GeminiOcrGui
{
	public class AppSettings
	{
		public string ApiKey { get; set; } = "";
		public string ImageFolder { get; set; } = "";
		public string OutputFile { get; set; } = "";
		public decimal WaitMs { get; set; } = 4000;
		public decimal TargetMb { get; set; } = 2.0m;
		public decimal MaxImages { get; set; } = 4;
		public decimal PenWidth { get; set; } = 4;
		public decimal LinesPerPage { get; set; } = 10;
		public decimal CharsPerLine { get; set; } = 28;
		public decimal MinFillRate { get; set; } = 45;
		public bool ShowPreview { get; set; } = true;

		private static readonly string DefaultPath = Path.Combine(AppContext.BaseDirectory, "settings.json");

		public static AppSettings Load()
		{
			if (!File.Exists(DefaultPath)) return new AppSettings();
			try
			{
				string json = File.ReadAllText(DefaultPath, Encoding.UTF8);
				return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
			}
			catch
			{
				return new AppSettings();
			}
		}

		public void Save()
		{
			try
			{
				string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
				File.WriteAllText(DefaultPath, json, Encoding.UTF8);
			}
			catch { }
		}
	}
}
