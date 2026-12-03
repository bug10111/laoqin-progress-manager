// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 老秦进度管理软件贡献者

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LaoQin.ProgressManager;

internal static class TeamDialogs
{
    private const string ServiceAddressFile = "team-server-url.txt";

    internal static Store SignIn(string directory)
    {
        string addressFile = Path.Combine(directory, ServiceAddressFile);
        string serviceAddress = ReadAddress(addressFile);
        // 首次启动先完成云端配置，取消后直接退出启动流程。
        if (serviceAddress == null)
        {
            serviceAddress = ConfigureService(null, addressFile, "");
            if (serviceAddress == null)
                return null;
        }

        var window = CreateEntryWindow("登录老秦进度管理软件");
        var panel = CreateEntryPanel("登录团队工作区");
        var username = new TextBox { MaxLength = 128 };
        var password = PasswordField();
        var remember = new CheckBox { Content = "记住密码", Margin = new Thickness(0, 12, 0, 0) };
        var preferences = new TeamLoginPreferences(directory);
        string prefilledUsername = null;
        bool restoring = false;
        AutomationProperties.SetName(username, "登录账号");
        AutomationProperties.SetName(password, "密码");
        Ui.Label(panel, "登录账号", username);
        Ui.Label(panel, "密码", password);
        panel.Children.Add(remember);

        void RestoreLoginFields()
        {
            var saved = preferences.Load(serviceAddress);
            restoring = true;
            username.Text = saved?.Username ?? "";
            password.Password = saved?.Password ?? "";
            prefilledUsername = saved?.Password == null ? null : saved.Username;
            remember.IsChecked = prefilledUsername != null;
            restoring = false;
        }

        void FocusLoginInput()
        {
            if (string.IsNullOrWhiteSpace(username.Text)) username.Focus();
            else password.Focus();
        }

        username.TextChanged += (_, _) =>
        {
            // 保存的密码只可用于它所属的登录账号。
            if (restoring || prefilledUsername == null ||
                string.Equals(username.Text.Trim(), prefilledUsername, StringComparison.OrdinalIgnoreCase))
                return;

            prefilledUsername = null;
            password.Clear();
            restoring = true;
            remember.IsChecked = false;
            restoring = false;
        };
        remember.Unchecked += (_, _) =>
        {
            if (!restoring)
                WriteLoginPreferences(window, () => preferences.ForgetPassword(serviceAddress, username.Text.Trim()));
        };
        RestoreLoginFields();

        var settings = Ui.Button("连接设置", () =>
        {
            var updated = ConfigureService(window, addressFile, serviceAddress);
            if (updated == null || updated == serviceAddress)
                return;

            // 切换服务时按新地址读取本地信息，清掉为原服务输入的内容。
            serviceAddress = updated;
            RestoreLoginFields();
            FocusLoginInput();
        });
        Store result = null;
        AddActions(panel, window, "登录", async () =>
        {
            var suppliedPassword = password.Password;
            if (string.IsNullOrWhiteSpace(username.Text) || suppliedPassword.Length == 0)
                throw new InvalidOperationException("请输入登录账号和密码。");

            TeamClient client = await TeamClient.LoginAsync(serviceAddress, username.Text, suppliedPassword);
            try
            {
                string effectivePassword = suppliedPassword;
                // 初始或重置密码只能用于改密，完成后才能加载工作区。
                if (client.Identity.MustChangePassword && !ChangePassword(window,
                    async (current, next) =>
                    {
                        await client.ChangePasswordAsync(current, next);
                        effectivePassword = next;
                    }, suppliedPassword))
                {
                    password.Clear();
                    await client.LogoutAsync();
                    return;
                }

                result = await Store.OpenTeamAsync(client, directory);
                client = null;
                WriteLoginPreferences(window, () => preferences.Save(serviceAddress, result.Username,
                    remember.IsChecked == true ? effectivePassword : null));
                password.Clear();
                window.DialogResult = true;
            }
            finally
            {
                client?.Dispose();
            }
        }, settings);
        window.Content = panel;
        window.Loaded += (_, _) => FocusLoginInput();
        return window.ShowDialog() == true ? result : null;
    }

    private static void WriteLoginPreferences(Window owner, Action write)
    {
        try { write(); }
        catch (InvalidOperationException error)
        {
            MessageBox.Show(owner, error.Message, "老秦", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string ConfigureService(Window owner, string addressFile, string currentAddress)
    {
        var window = CreateEntryWindow("云端连接设置");
        if (owner != null)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowInTaskbar = false;
        }

        var panel = CreateEntryPanel("配置云端连接");
        var hint = Ui.Text("填写管理员提供的团队服务地址，验证通过后会保存到本机。", 14, Ui.Muted);
        hint.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(hint);
        var address = new TextBox { Text = currentAddress, MaxLength = 2048 };
        AutomationProperties.SetName(address, "团队服务地址");
        Ui.Label(panel, "团队服务地址", address);

        string result = null;
        AddActions(panel, window, "验证并保存", async () =>
        {
            var verified = await TeamClient.VerifyServiceAsync(address.Text);
            if (!window.IsVisible)
                return;

            // 仅在服务验证和本地写入均成功后进入登录。
            SaveAddress(addressFile, verified.AbsoluteUri);
            result = verified.AbsoluteUri;
            window.DialogResult = true;
        });
        window.Content = panel;
        window.Loaded += (_, _) => address.Focus();
        return window.ShowDialog() == true ? result : null;
    }

    private static Window CreateEntryWindow(string title) => new Window
    {
        Title = title,
        Width = 480,
        MinWidth = 420,
        SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Background = Brushes.White
    };

    private static StackPanel CreateEntryPanel(string title)
    {
        var panel = Ui.Stack();
        panel.Margin = new Thickness(32);
        panel.MaxWidth = 480;
        panel.Children.Add(Ui.Text(title, 28, null, true));
        return panel;
    }

    internal static void ChangePassword(Window owner, Store store) =>
        ChangePassword(owner, async (current, next) =>
        {
            if (!await store.ChangeTeamPasswordAsync(current, next))
                MessageBox.Show(owner, "密码已修改，但未能更新本机记住的密码。", "老秦", MessageBoxButton.OK, MessageBoxImage.Warning);
        }, null);

    private static bool ChangePassword(Window owner, Func<string, string, Task> savePassword, string initialPassword)
    {
        bool initial = initialPassword != null;
        string title = initial ? "设置新密码" : "修改密码";
        var window = Ui.Dialog(owner, title, 420);
        var panel = Ui.Stack();
        panel.Margin = new Thickness(24);
        panel.Children.Add(Ui.Text(title, 20, null, true));
        if (initial)
            panel.Children.Add(Ui.Text("请设置新密码后进入工作区。", 14, Ui.Muted));

        var current = PasswordField();
        if (!initial)
            Ui.Label(panel, "当前密码", current);
        var next = PasswordField();
        var confirm = PasswordField();
        Ui.Label(panel, "新密码", next);
        Ui.Label(panel, "确认新密码", confirm);
        AddActions(panel, window, "保存密码", async () =>
        {
            if (next.Password != confirm.Password)
                throw new InvalidOperationException("两次输入的新密码不一致。");
            await savePassword(initialPassword ?? current.Password, next.Password);
            current.Clear();
            next.Clear();
            confirm.Clear();
            window.DialogResult = true;
        });
        window.Content = panel;
        window.Loaded += (_, _) => (initial ? next : current).Focus();
        return window.ShowDialog() == true;
    }

    internal static async Task EditAccountAsync(Window owner, Store store, string personId, string personName)
    {
        string existing = await store.GetAccountAsync(personId);
        var window = Ui.Dialog(owner, "账号设置 · " + personName, 440);
        var panel = Ui.Stack();
        panel.Margin = new Thickness(24);
        panel.Children.Add(Ui.Text(personName, 20, null, true));
        var username = new TextBox { Text = existing ?? "", MaxLength = 128 };
        Ui.Label(panel, "登录账号", username);

        var status = Ui.Text(string.IsNullOrEmpty(existing) ? "新账号使用初始密码 123456。" : "", 14, Ui.Muted);
        status.Margin = new Thickness(0, 8, 0, 0);
        status.Visibility = string.IsNullOrEmpty(existing) ? Visibility.Visible : Visibility.Collapsed;
        panel.Children.Add(status);
        if (!string.IsNullOrEmpty(existing))
        {
            var reset = Ui.ButtonAsync("重置密码", window, async () =>
            {
                var confirmation = "将“" + personName + "”的密码重置为 123456？其当前登录会失效。";
                if (MessageBox.Show(window, confirmation, "确认重置密码", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                    return;
                await store.ResetAccountPasswordAsync(personId);
                status.Text = "密码已重置。该成员下次登录须设置新密码。";
                status.Visibility = Visibility.Visible;
            });
            reset.Margin = new Thickness(0, 16, 0, 0);
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(reset);
        }

        AddActions(panel, window, "保存账号", async () =>
        {
            if (string.IsNullOrWhiteSpace(username.Text))
                throw new InvalidOperationException("请输入登录账号。");
            await store.SetAccountAsync(personId, username.Text.Trim());
            window.DialogResult = true;
        });
        window.Content = panel;
        window.Loaded += (_, _) => username.Focus();
        window.ShowDialog();
    }

    internal static bool EditTaskStatus(Window owner, Store store, string taskId)
    {
        var task = store.Data.Tasks.FirstOrDefault(x => x.Id == taskId && x.PersonId == store.PersonId);
        if (task == null)
            return false;

        var window = Ui.Dialog(owner, "更新任务状态", 420);
        var panel = Ui.Stack();
        panel.Margin = new Thickness(24);
        panel.Children.Add(Ui.Text(task.Name, 20, null, true));
        var status = new ComboBox { ItemsSource = Model.Statuses, SelectedItem = task.Status };
        Ui.Label(panel, "任务状态", status);
        AddActions(panel, window, "保存状态", async () =>
        {
            await store.UpdateMemberStatusAsync(taskId, (string)status.SelectedItem);
            window.DialogResult = true;
        });
        window.Content = panel;
        window.Loaded += (_, _) => status.Focus();
        return window.ShowDialog() == true;
    }

    private static PasswordBox PasswordField() => new PasswordBox
    {
        MaxLength = 512,
        MinHeight = 36,
        Padding = new Thickness(8),
        BorderBrush = Ui.Line,
        Background = Brushes.White,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static void AddActions(Panel panel, Window owner, string saveText, Func<Task> save, Button settings = null)
    {
        var footer = new DockPanel { Margin = new Thickness(0, 24, 0, 0) };
        if (settings != null)
        {
            DockPanel.SetDock(settings, Dock.Left);
            footer.Children.Add(settings);
        }
        var actions = Ui.Stack(true);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var cancel = new Button { Content = "取消", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        actions.Children.Add(cancel);
        var confirm = Ui.ButtonAsync(saveText, owner, save, true);
        confirm.IsDefault = true;
        actions.Children.Add(confirm);
        footer.Children.Add(actions);
        panel.Children.Add(footer);
    }

    private static string ReadAddress(string path)
    {
        try
        {
            // 复用已保存的地址，既有用户升级后可直接登录。
            if (File.Exists(path) && TeamClient.TryNormalizeServiceAddress(File.ReadAllText(path), out var saved))
                return saved.AbsoluteUri;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("无法读取团队服务地址：{0}", error.GetType().Name);
        }

        var provisioned = Environment.GetEnvironmentVariable("LAOQIN_SERVER_URL");
        return TeamClient.TryNormalizeServiceAddress(provisioned, out var address) ? address.AbsoluteUri : null;
    }

    private static void SaveAddress(string path, string address)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Store.SafeOutput(path, Encoding.UTF8.GetBytes(address));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("无法保存云端连接设置，请检查本机配置目录的写入权限。", error);
        }
    }
}
