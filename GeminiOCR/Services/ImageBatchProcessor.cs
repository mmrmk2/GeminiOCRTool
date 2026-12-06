using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace GeminiOcrGui
{
	public static class ImageBatchProcessor
	{
		public static (byte[] JpegBytes, List<string> IncludedPaths) BuildCombinedImageBatch(
			List<(int AllIndex, string Path)> pendingItems,
			int startIndex,
			long targetBytes,
			int maxImagesPerBatch,
			float penWidth)
		{
			var includedPaths = new List<string>();
			var loadedBitmaps = new List<Bitmap>();
			byte[]? lastValidJpeg = null;

			try
			{
				for (int i = startIndex; i < pendingItems.Count && includedPaths.Count < maxImagesPerBatch; i++)
				{
					// 飛び地（間に処理済み画像がある場合）は連結しない
					if (i > startIndex && pendingItems[i].AllIndex != pendingItems[i - 1].AllIndex + 1)
						break;

					string path = pendingItems[i].Path;
					var bmp = new Bitmap(path);
					loadedBitmaps.Add(bmp);
					includedPaths.Add(path);

					byte[] currentJpeg = MergeHorizontallyRightToLeft(loadedBitmaps, penWidth);
					if (includedPaths.Count > 1 && currentJpeg.Length > targetBytes && lastValidJpeg != null)
					{
						loadedBitmaps.RemoveAt(loadedBitmaps.Count - 1);
						includedPaths.RemoveAt(includedPaths.Count - 1);
						bmp.Dispose();
						return (lastValidJpeg, includedPaths);
					}

					lastValidJpeg = currentJpeg;
					if (currentJpeg.Length >= targetBytes * 0.85)
						return (currentJpeg, includedPaths);
				}
				return (lastValidJpeg!, includedPaths);
			}
			finally
			{
				foreach (var bmp in loadedBitmaps)
					bmp.Dispose();
			}
		}

		private static byte[] MergeHorizontallyRightToLeft(List<Bitmap> bitmaps, float penWidth)
		{
			int gap = bitmaps.Count > 1 ? 12 : 0;
			int totalWidth = bitmaps.Sum(b => b.Width) + gap * (bitmaps.Count - 1);
			int maxHeight = bitmaps.Max(b => b.Height);

			using var canvas = new Bitmap(totalWidth, maxHeight);
			using (var g = Graphics.FromImage(canvas))
			{
				g.Clear(Color.White);
				using var dividerPen = new Pen(Color.LightGray, 2);
				using var guidePen = penWidth > 0 ? new Pen(Color.Red, penWidth) : null;

				int currentX = totalWidth;
				for (int i = 0; i < bitmaps.Count; i++)
				{
					Bitmap bmp = bitmaps[i];
					currentX -= bmp.Width;
					g.DrawImage(bmp, currentX, 0, bmp.Width, bmp.Height);

					if (guidePen != null)
					{
						int topY = DetectTopBaselineY(bmp);
						if (topY > 0)
							g.DrawLine(guidePen, currentX, topY, currentX + bmp.Width, topY);
					}

					if (i < bitmaps.Count - 1)
					{
						int lineX = currentX - (gap / 2);
						g.DrawLine(dividerPen, lineX, 0, lineX, maxHeight);
						currentX -= gap;
					}
				}
			}
			return EncodeJpeg(canvas, 85L);
		}

		private static int DetectTopBaselineY(Bitmap bmp)
		{
			int scanLimitY = bmp.Height / 4;
			int marginX = bmp.Width / 20;
			int state = 0;
			int blankLineCount = 0;

			for (int y = 2; y < scanLimitY; y++)
			{
				int darkPixels = 0;
				for (int x = marginX; x < bmp.Width - marginX; x += 2)
				{
					Color c = bmp.GetPixel(x, y);
					if (c.R < 180 && c.G < 180 && c.B < 180)
						darkPixels++;
				}

				bool hasInk = darkPixels >= 2;
				if (state == 0)
				{
					if (hasInk) state = 1;
					else if (++blankLineCount >= 15) state = 2;
				}
				else if (state == 1)
				{
					if (!hasInk)
					{
						if (++blankLineCount >= 15) state = 2;
					}
					else blankLineCount = 0;
				}
				else if (state == 2 && hasInk)
				{
					return Math.Max(0, y - 3);
				}
			}
			return -1;
		}

		private static byte[] EncodeJpeg(Image image, long quality)
		{
			var jpegEncoder = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
			using var encoderParams = new EncoderParameters(1);
			encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
			using var ms = new MemoryStream();
			image.Save(ms, jpegEncoder, encoderParams);
			return ms.ToArray();
		}
	}
}
