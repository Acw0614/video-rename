using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VideoRename
{

    public class ConfigForm : Form
    {
        TemplateEditor txtTemplate;
        TextBox txtCover;
        Button btnOk, btnCancel, btnDefault, btnClearCover;
        public string NameTemplate { get; private set; }
        public string CoverImage { get; private set; }

        public ConfigForm(string currentTemplate, string currentCover, Action onContextMenu = null)
        {
            Text = "模板设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
           Size = new Size(720, 360);
            MinimumSize = new Size(720, 360);

            // Use TableLayoutPanel for consistent layout
           var layout = new TableLayoutPanel
           {
               Dock = DockStyle.Fill,
               ColumnCount = 2,
               RowCount = 6,
              Padding = new Padding(20),
               AutoSize = false
           };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));  // Column 0: Input
            
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));   // Column 1: Button
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35F));   // Label 1: 命名模板
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // Template row
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));   // Tip row
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35F));   // Label 2: 默认封面图片
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // Cover row
           layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // Buttons row


            // Row 0: 命名模板 label
            var lbl1 = new Label 
            { 
                Text = "命名模板:", 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 9f), 
                ForeColor = Theme.Text,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 0, 0)
            };
            layout.Controls.Add(lbl1, 0, 0);
            layout.SetColumnSpan(lbl1, 2);

            // Row 1: Template input + Default button
            txtTemplate = new TemplateEditor
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Panel,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 3, 8, 3)
            };
            txtTemplate.Display = TemplateTokens.ToDisplay(currentTemplate);
            layout.Controls.Add(txtTemplate, 0, 1);

            btnDefault = new Button 
            { 
                Text = "插入字段",
                Dock = DockStyle.Right,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnDefault.FlatAppearance.BorderColor = Theme.Border;
            btnDefault.FlatAppearance.BorderSize = 1;
            btnDefault.Click += (s, e) =>
            {
                try
                {
                    var menu = new FieldMenu();
                    menu.OnFieldClicked += (s, args) => { txtTemplate.AddField(args.Label); menu.Close(); };
                    menu.ShowBelow(btnDefault, TemplateTokens.GetFieldLabels());
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"字段菜单打开失败:\n{ex.Message}\n\n{ex.StackTrace}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            layout.Controls.Add(btnDefault, 1, 1);

            // Row 2: Tip
            var lblTip = new Label 
            { 
            Text = "常用模板：" + TemplateTokens.ToDisplay(TemplateTokens.DEFAULT_TEMPLATE) + "；大小 清晰度P 清晰度等级 时长 年月日",
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 8.5f), 
                ForeColor = Theme.Dim,
                TextAlign = ContentAlignment.TopLeft,
                Margin = new Padding(0, 5, 0, 5)
            };
            layout.Controls.Add(lblTip, 0, 2);
            layout.SetColumnSpan(lblTip, 2);

            // Row 3: 默认封面图片 label (单独一行，跨 2 列)
            var lbl2 = new Label 
            { 
                Text = "默认封面图片（可选）:", 
                AutoSize = true, 
                Font = new Font("Microsoft YaHei UI", 9f), 
                ForeColor = Theme.Text,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 0, 0)
            };
            layout.Controls.Add(lbl2, 0, 3);
            layout.SetColumnSpan(lbl2, 2);

            // Row 4: Cover input (click to browse) + Clear button
            // 保存的封面可能早就被删掉/移走了。运行时两处入口（MainForm.Run / SilentRunner）
            // 都是靠 File.Exists 兜底的，所以这里也要按同一口径显示：文件不在了就当没设过，
            // 否则用户会以为那个封面还在生效，而实际上根本不会被应用。
            string coverToShow = currentCover ?? string.Empty;
            bool coverFileMissing = coverToShow.Length > 0 && !File.Exists(coverToShow);
            if (coverFileMissing) coverToShow = string.Empty;

            txtCover = new TextBox
          {
              Text = coverToShow,
                Dock = DockStyle.Fill,
                AutoSize = false,
                MinimumSize = new Size(0, 38),
               Font = new Font("Microsoft YaHei UI", 9f),
               BackColor = Theme.Panel,
               ForeColor = Theme.Text,
               BorderStyle = BorderStyle.FixedSingle,
               Margin = new Padding(0, 3, 8, 3)
           };
            if (coverFileMissing)
                txtCover.PlaceholderText = "原封面文件已不存在，已清空";
            // Click on cover textbox to open file dialog
            txtCover.Click += (s, e) => {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = "图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif", Title = "选择默认封面图片" }) {
                    if (ofd.ShowDialog(this) == DialogResult.OK) txtCover.Text = ofd.FileName;
                }
            };
            // Also open on Enter key
            txtCover.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter) {
                    using (OpenFileDialog ofd = new OpenFileDialog { Filter = "图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif", Title = "选择默认封面图片" }) {
                        if (ofd.ShowDialog(this) == DialogResult.OK) txtCover.Text = ofd.FileName;
                    }
                }
            };
            layout.Controls.Add(txtCover, 0, 4);

            btnClearCover = new Button 
            { 
                Text = "清空", 
                Dock = DockStyle.Right,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnClearCover.FlatAppearance.BorderColor = Theme.Border;
            btnClearCover.FlatAppearance.BorderSize = 1;
            btnClearCover.Click += (s, e) => { txtCover.Text = ""; };
            layout.Controls.Add(btnClearCover, 1, 4);

// Row 5: 右键菜单 (col 0 left) + 确定 (col 1 right) on same row
            btnCancel = new Button
            {
                Text = "右键菜单",
                Dock = DockStyle.None,
                Anchor = AnchorStyles.Left | AnchorStyles.Top,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnCancel.FlatAppearance.BorderColor = Theme.Border;
            btnCancel.FlatAppearance.BorderSize = 1;
            btnCancel.Text = ContextMenus.Installed() ? "卸载右键菜单" : "安装右键菜单";
            btnCancel.Click += (s, e) =>
            {
                onContextMenu?.Invoke();
                btnCancel.Text = ContextMenus.Installed() ? "卸载右键菜单" : "安装右键菜单";
            };
            layout.Controls.Add(btnCancel, 0, 5);

            // Row 5 col 1: 确定 button
            btnOk = new Button
            {
                Text = "确定",
                DialogResult = DialogResult.OK,
                Dock = DockStyle.None,
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Size = new Size(120, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Accent,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9f),
                Margin = new Padding(0, 3, 0, 3)
            };
            btnOk.FlatAppearance.BorderColor = Theme.Accent;
            btnOk.FlatAppearance.BorderSize = 1;
            layout.Controls.Add(btnOk, 1, 5);

            Controls.Add(layout);
            
            // Ensure values are captured when OK is clicked
            btnOk.Click += (s, e) => { NameTemplate = txtTemplate.Template; CoverImage = txtCover.Text.Trim(); };
            
            FormClosing += (s, e) => {
                if (DialogResult == DialogResult.OK) {
                    NameTemplate = txtTemplate.Template;
                    CoverImage = txtCover.Text.Trim();
                }
            };

            AcceptButton = btnOk; 
            CancelButton = btnOk;
            
            ApplyTheme();
        }

        public void ApplyTheme() {
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            txtTemplate.BackColor = Theme.Panel;
            txtTemplate.ApplyTheme();
            txtCover.BackColor = Theme.Panel;
            txtCover.ForeColor = Theme.Text;
            btnDefault.BackColor = Theme.Panel;
            btnDefault.ForeColor = Theme.Text;
            btnDefault.FlatAppearance.BorderColor = Theme.Border;
            btnClearCover.BackColor = Theme.Panel;
            btnClearCover.ForeColor = Theme.Text;
            btnClearCover.FlatAppearance.BorderColor = Theme.Border;
            btnOk.BackColor = Theme.Accent;
            btnOk.FlatAppearance.BorderColor = Theme.Accent;
            btnOk.ForeColor = Color.White;
            btnCancel.BackColor = Theme.Panel;
            btnCancel.FlatAppearance.BorderColor = Theme.Border;
            btnCancel.ForeColor = Theme.Text;
            foreach (Control c in Controls) {
                if (c is Label l) l.ForeColor = (l.ForeColor == Theme.Dim) ? Theme.Dim : Theme.Text;
            }
        }
    }
}
