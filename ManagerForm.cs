using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ActionCenterWheel
{
    internal sealed class ManagerForm : Form
    {
        private readonly Label status = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly Button toggle = MakeButton("启动(&S)", "启动滚轮手势", 0);
        private readonly CheckBox autoStart = new CheckBox
        {
            Text = "登录 Windows 时自动启动(&A)",
            AccessibleName = "登录 Windows 时自动启动",
            AutoSize = true,
            TabIndex = 1
        };
        private readonly Label startupHelp = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        private readonly Button uninstall = MakeButton("卸载…(&U)", "卸载通知中心滚轮", 2);
        private readonly System.Windows.Forms.Timer refreshTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        private bool? running;
        private bool refreshing;
        private bool changingRunState;

        internal ManagerForm()
        {
            Text = "通知中心滚轮";
            AccessibleName = Text;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Font;
            AutoScaleDimensions = new SizeF(7F, 15F);
            Font = SystemFonts.MessageBoxFont;
            ClientSize = new Size(448, 192);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowOnly;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(20, 14, 20, 16),
                ColumnCount = 2,
                RowCount = 5
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int row = 0; row < layout.RowCount; row++)
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            status.Margin = new Padding(0, 5, 8, 8);
            status.Text = "正在读取滚轮手势状态…";
            toggle.Margin = new Padding(0, 0, 0, 8);
            toggle.Anchor = AnchorStyles.Right;
            toggle.Enabled = false;
            layout.Controls.Add(status, 0, 0);
            layout.Controls.Add(toggle, 1, 0);

            autoStart.Margin = new Padding(0, 9, 0, 4);
            autoStart.Enabled = false;
            layout.Controls.Add(autoStart, 0, 1);
            layout.SetColumnSpan(autoStart, 2);

            startupHelp.Margin = new Padding(0, 0, 0, 13);
            layout.Controls.Add(startupHelp, 0, 2);
            layout.SetColumnSpan(startupHelp, 2);

            var closeHint = new Label
            {
                Text = "关闭此窗口不会停止已启动的手势。",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 11)
            };
            layout.Controls.Add(closeHint, 0, 3);
            layout.SetColumnSpan(closeHint, 2);

            uninstall.Margin = new Padding(0);
            uninstall.Anchor = AnchorStyles.Left;
            uninstall.Visible = false;
            layout.Controls.Add(uninstall, 0, 4);

            var close = MakeButton("关闭(&C)", "关闭管理窗口", 3);
            close.Margin = new Padding(0);
            close.Anchor = AnchorStyles.Right;
            close.Click += delegate { Close(); };
            CancelButton = close;
            layout.Controls.Add(close, 1, 4);
            Controls.Add(layout);

            toggle.Click += ToggleRunState;
            autoStart.CheckedChanged += ChangeAutoStart;
            uninstall.Click += Uninstall;
            refreshTimer.Tick += delegate { RefreshState(); };
            Shown += delegate
            {
                RefreshState();
                refreshTimer.Start();
                ActiveControl = toggle.Enabled ? toggle : close;
            };
        }

        private static Button MakeButton(string text, string accessibleName, int tabIndex)
        {
            return new Button
            {
                Text = text,
                AccessibleName = accessibleName,
                TabIndex = tabIndex,
                AutoSize = true,
                MinimumSize = new Size(88, 30),
                UseVisualStyleBackColor = true
            };
        }

        private void RefreshState()
        {
            refreshing = true;
            try
            {
                if (!changingRunState)
                {
                    try { running = ServiceControl.IsRunning(); }
                    catch (Exception) { running = null; }

                    status.Text = !running.HasValue ? "无法读取滚轮手势状态。" :
                        running.Value ? "滚轮手势：正在运行" : "滚轮手势：已暂停";
                    toggle.Text = running == true ? "暂停(&S)" : "启动(&S)";
                    toggle.AccessibleName = running == true ? "暂停滚轮手势" : "启动滚轮手势";
                    toggle.Enabled = running.HasValue;
                }

                bool? installed;
                try { installed = ServiceControl.IsInstalled(); }
                catch (Exception) { installed = null; }

                uninstall.Visible = installed == true;
                uninstall.Enabled = installed == true && !changingRunState;
                if (installed == true)
                {
                    try
                    {
                        autoStart.Checked = ServiceControl.GetAutoStart();
                        autoStart.Enabled = true;
                        startupHelp.Text = "应用到当前 Windows 用户。";
                    }
                    catch (Exception)
                    {
                        autoStart.Enabled = false;
                        startupHelp.Text = "无法读取自动启动设置。";
                    }
                }
                else
                {
                    autoStart.Checked = false;
                    autoStart.Enabled = false;
                    startupHelp.Text = installed == false ? "便携模式。安装后可使用自动启动。" : "无法读取安装状态。";
                }
            }
            finally { refreshing = false; }
        }

        private async void ToggleRunState(object sender, EventArgs args)
        {
            if (changingRunState || !running.HasValue) return;
            bool stop = running.Value;
            changingRunState = true;
            toggle.Enabled = false;
            uninstall.Enabled = false;
            status.Text = stop ? "正在暂停滚轮手势…" : "正在启动滚轮手势…";

            string error = null;
            try
            {
                if (!stop) ServiceControl.Start();
                bool changed = await Task.Run(delegate
                {
                    if (stop) return ServiceControl.StopAndWait(3000);

                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        if (ServiceControl.IsRunning()) return true;
                        Thread.Sleep(100);
                    }
                    return ServiceControl.IsRunning();
                });
                if (!changed)
                    error = stop ? "等待滚轮手势停止超时。请重试。" : "未检测到滚轮手势启动。请重试。";
            }
            catch (Exception ex)
            {
                error = (stop ? "无法暂停滚轮手势：" : "无法启动滚轮手势：") + ex.Message;
            }
            finally
            {
                changingRunState = false;
                if (!IsDisposed) RefreshState();
            }
            if (error != null && !IsDisposed) ShowError(error);
        }

        private void ChangeAutoStart(object sender, EventArgs args)
        {
            if (refreshing || !autoStart.Enabled) return;
            try { ServiceControl.SetAutoStart(autoStart.Checked); }
            catch (Exception ex)
            {
                RefreshState();
                ShowError("无法更改自动启动设置：" + ex.Message);
            }
        }

        private void Uninstall(object sender, EventArgs args)
        {
            try { ServiceControl.RequestUninstall(); }
            catch (Exception ex)
            {
                RefreshState();
                ShowError("无法打开 Windows 卸载程序：" + ex.Message);
                return;
            }
            Close();
        }

        private void ShowError(string message)
        {
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) refreshTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
