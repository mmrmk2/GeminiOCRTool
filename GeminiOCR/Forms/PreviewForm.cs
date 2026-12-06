using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace GeminiOcrGui
{
	public class PreviewForm : Form
	{
		private readonly PictureBox _pictureBox;

		public PreviewForm()
		{
			this.Text = "送信画像プレビュー（赤い基準線・結合確認）";
			this.Size = new Size(900, 650);
			this.StartPosition = FormStartPosition.Manual;
			this.Location = new Point(50, 50);

			_pictureBox = new PictureBox
			{
				Dock = DockStyle.Fill,
				SizeMode = PictureBoxSizeMode.Zoom,
				BackColor = Color.DimGray
			};
			this.Controls.Add(_pictureBox);

			this.FormClosing += (s, e) =>
			{
				if (e.CloseReason == CloseReason.UserClosing)
				{
					e.Cancel = true;
					this.Hide();
				}
			};
		}

		public void UpdateImage(byte[] jpegBytes, string titleInfo)
		{
			if (this.InvokeRequired)
			{
				this.Invoke(() => UpdateImage(jpegBytes, titleInfo));
				return;
			}
			this.Text = $"送信画像プレビュー - {titleInfo}";
			var oldImage = _pictureBox.Image;
			using var ms = new MemoryStream(jpegBytes);
			_pictureBox.Image = Image.FromStream(ms);
			oldImage?.Dispose();

			if (!this.Visible)
				this.Show();
		}
	}
}
