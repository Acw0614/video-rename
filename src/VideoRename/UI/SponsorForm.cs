using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace VideoRename
{

    public class SponsorForm : Form
    {
        public SponsorForm()
        {
            Text = "赞助开发者";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Size = new Size(460, 420);
            MinimumSize = new Size(460, 420);

            var lbl = new Label
            {
                Text = "视频重命名是一款免费工具\n\n如果觉得好用，欢迎赞助支持：",
                Location = new Point(30, 30),
                Size = new Size(400, 70),
                Font = new Font("Microsoft YaHei UI", 10f),
                ForeColor = Theme.Text
            };

            var lnkGitHub = new LinkLabel 
            { 
                Text = "GitHub Sponsors", 
                Location = new Point(30, 120), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold), 
                LinkColor = Theme.Gold, ActiveLinkColor = Theme.Gold, VisitedLinkColor = Theme.Dim, BackColor = Theme.Panel
            };
            lnkGitHub.LinkClicked += (s, e) => { try { Process.Start("https://github.com/sponsors"); } catch { } };

            var lnkAlipay = new LinkLabel 
            { 
                Text = "支付宝 扫码赞助", 
                Location = new Point(30, 170), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 11f), 
                LinkColor = Theme.Gold, ActiveLinkColor = Theme.Gold, VisitedLinkColor = Theme.Dim, BackColor = Theme.Panel
            };
            lnkAlipay.LinkClicked += (s, e) => { try { Process.Start("https://github.com/sponsors"); } catch { } };

            var lnkWechat = new LinkLabel 
            { 
                Text = "微信 扫码赞助", 
                Location = new Point(30, 220), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 11f), 
                LinkColor = Theme.Gold, ActiveLinkColor = Theme.Gold, VisitedLinkColor = Theme.Dim, BackColor = Theme.Panel
            };
            lnkWechat.LinkClicked += (s, e) => { try { Process.Start("https://github.com/sponsors"); } catch { } };

            var lblNote = new Label 
            { 
                Text = "(点击链接将跳转到 GitHub Sponsors 页面)", 
                Location = new Point(30, 275), 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 9f), 
                ForeColor = Theme.Dim 
            };

            var btnClose = new Button { Text = "关闭", DialogResult = DialogResult.OK, Width = 80, Height = 32, Location = new Point(340, 340),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Theme.OnAccent,
                Font = new Font("Microsoft YaHei UI", 9f) };
            btnClose.FlatAppearance.BorderColor = Theme.Accent;

            Controls.AddRange(new Control[] { lbl, lnkGitHub, lnkAlipay, lnkWechat, lblNote, btnClose });
            AcceptButton = btnClose;
            Theme.ApplyNativeChrome(this);
            Theme.ApplyNativeParts(this);
        }
    }
}
