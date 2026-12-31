using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 账户与 ASKCLOUD 问云页面：支持左侧扫码 / 右侧密码登录界面，以及本地账户头像裁切、UID 与用户名配置。
/// </summary>
public sealed partial class SettingsWindow
{
    private int _qrSeed = Random.Shared.Next(1000, 999999);
    private Bitmap? _accountPageAvatarBitmap;

    private void DisposeAccountPageAvatar()
    {
        _accountPageAvatarBitmap?.Dispose();
        _accountPageAvatarBitmap = null;
    }

    private void BuildAccountPage(StackPanel host, StackPanel headerActions)
    {
        DisposeAccountPageAvatar();
        var s = CurrentSettings;
        var hasAvatar = !string.IsNullOrWhiteSpace(s.AccountAvatarPath) && File.Exists(s.AccountAvatarPath);

        if (hasAvatar)
        {
            _accountPageAvatarBitmap = TryLoadBitmapSafe(s.AccountAvatarPath);
            hasAvatar = _accountPageAvatarBitmap is not null;
        }

        // 1. 顶部当前本地账户名片
        host.Children.Add(BuildAccountIdentityHeroCard(s, hasAvatar));

        // 2. ASKCLOUD 问云登录面板（左扫码登录 · 右密码登录）
        host.Children.Add(CreateSectionHeader("ASKCLOUD 问云登录", "登录云端账户后将支持多教室加密配置漫游、名册同步与跨端联动（服务端筹备中）"));
        host.Children.Add(BuildAskCloudSignInCard());

        // 3. 本地账户资料编辑（用户名 / UID / 备注 / 头像裁切）
        host.Children.Add(CreateSectionHeader("本地账户资料", "离线状态下可直接使用本地账户，自定义头像、UID 与显示名称并持久保存在本机"));
        host.Children.Add(BuildLocalAccountEditorCard(s, hasAvatar));

        // 4. 快捷关联入口
        var openDataBtn = new Button
        {
            Content = "打开数据目录",
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        openDataBtn.Click += (_, _) => OnOpenDataDirClick(this, new Avalonia.Interactivity.RoutedEventArgs());
        host.Children.Add(CreateActionCard(
            "本地账户与配置存储",
            $"当前模式：{App.CurrentApp.Paths.GetStorageModeDisplayName()} · 全部账户资料与头像保存在本机数据目录。",
            openDataBtn,
            FluentIcons.FolderOpenRegular));
    }

    private Border BuildAccountIdentityHeroCard(InkGlideSettings s, bool hasAvatar)
    {
        var avatarVisual = new Grid { Width = 72, Height = 72 };
        var avatarBorder = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(36),
            ClipToBounds = true,
            Background = new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF3B3B3B") : Color.Parse("#FFE6E6E6")),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1.5),
            Child = hasAvatar
                ? (Control)new Image { Source = _accountPageAvatarBitmap, Stretch = Stretch.UniformToFill }
                : CreateIconText(FluentIcons.PersonFilled, 32, ResolveSecondaryTextBrush())
        };
        avatarVisual.Children.Add(avatarBorder);

        var cameraBadge = new Button
        {
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(13),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = ResolveCardBackgroundBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Content = CreateIconText(FluentIcons.CameraRegular, 12.5, ResolvePrimaryTextBrush())
        };
        ToolTip.SetTip(cameraBadge, "选择并裁切头像");
        cameraBadge.Click += async (_, _) => await PickAndCropAccountAvatarAsync();
        avatarVisual.Children.Add(cameraBadge);

        var copyUidBtn = new Button
        {
            Padding = new Thickness(7, 2.5),
            CornerRadius = new CornerRadius(5),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"UID {s.AccountUid}",
                        FontSize = 11.5,
                        FontWeight = FontWeight.Medium,
                        Foreground = ResolveSecondaryTextBrush(),
                        VerticalAlignment = VerticalAlignment.Center
                    },
                    CreateIconText(FluentIcons.CopyRegular, 11.5, ResolveSecondaryTextBrush())
                }
            }
        };
        ToolTip.SetTip(copyUidBtn, "点击复制账户 UID");
        copyUidBtn.Click += async (_, _) => await CopyAccountUidAsync(s.AccountUid);

        var subtitleText = string.IsNullOrWhiteSpace(s.AccountSignature)
            ? "当前正在使用本地账户 · 数据仅保存在本机"
            : s.AccountSignature;

        var changeAvatarBtn = new Button
        {
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Content = CreateIconLabel(FluentIcons.ImageRegular, "更换头像", 13.5)
        };
        changeAvatarBtn.Click += async (_, _) => await PickAndCropAccountAvatarAsync();

        return CreateBentoCardShell(new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,16,*,Auto"),
            Children =
            {
                avatarVisual,
                SetCol(new StackPanel
                {
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = s.AccountUsername,
                                    FontSize = 20,
                                    FontWeight = FontWeight.SemiBold,
                                    VerticalAlignment = VerticalAlignment.Center
                                },
                                CreateStatusPill("本地账户", Color.Parse("#FF10B981"))
                            }
                        },
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                copyUidBtn,
                                new TextBlock
                                {
                                    Text = subtitleText,
                                    FontSize = 12,
                                    Foreground = ResolveSecondaryTextBrush(),
                                    VerticalAlignment = VerticalAlignment.Center,
                                    TextTrimming = TextTrimming.CharacterEllipsis
                                }
                            }
                        }
                    }
                }, 2),
                SetCol(changeAvatarBtn, 3)
            }
        });
    }

    private Border BuildAskCloudSignInCard()
    {
        var feedbackBanner = new Border
        {
            IsVisible = false,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(11, 8),
            Margin = new Thickness(0, 6, 0, 0),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1)
        };
        var feedbackText = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveSecondaryTextBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        feedbackBanner.Child = feedbackText;

        void ShowNotice(string text)
        {
            feedbackText.Text = text;
            feedbackBanner.IsVisible = true;
        }

        // 左侧：扫码登录面板
        var qrControl = new AskCloudQrPreviewControl
        {
            Width = 148,
            Height = 148,
            Seed = _qrSeed,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var refreshQrBtn = new Button
        {
            Padding = new Thickness(10, 4),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Content = CreateIconLabel(FluentIcons.ArrowSyncRegular, "刷新二维码", 12.5)
        };
        refreshQrBtn.Click += (_, _) =>
        {
            _qrSeed = Random.Shared.Next(1000, 999999);
            qrControl.Seed = _qrSeed;
            ShowNotice("已刷新会话二维码；ASKCLOUD 问云云端认证尚未开放公测，当前可直接使用下方本地账户。");
        };

        var leftQrPanel = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 6),
            Children =
            {
                new TextBlock
                {
                    Text = "扫码登录",
                    FontSize = 14.5,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                new Border
                {
                    Padding = new Thickness(10),
                    CornerRadius = new CornerRadius(10),
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.Parse("#1F000000")),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = qrControl
                },
                new TextBlock
                {
                    Text = "使用 ASKCLOUD 问云客户端扫一扫",
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                refreshQrBtn
            }
        };

        // 中部竖向分隔线
        var midDivider = new Grid
        {
            RowDefinitions = RowDefinitions.Parse("*,Auto,*"),
            Margin = new Thickness(12, 8),
            Children =
            {
                new Border { Width = 1, Background = ResolveCardStrokeBrush(), HorizontalAlignment = HorizontalAlignment.Center },
                SetRow(new TextBlock
                {
                    Text = "或",
                    FontSize = 11.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    Margin = new Thickness(0, 8),
                    HorizontalAlignment = HorizontalAlignment.Center
                }, 1),
                SetRow(new Border { Width = 1, Background = ResolveCardStrokeBrush(), HorizontalAlignment = HorizontalAlignment.Center }, 2)
            }
        };

        // 右侧：账号密码登录面板
        var accountBox = new TextBox
        {
            PlaceholderText = "ASKCLOUD 账号 / 邮箱 / UID",
            Height = 36
        };

        var passwordBox = new TextBox
        {
            PlaceholderText = "请输入登录密码",
            PasswordChar = '•',
            Height = 36
        };

        var isPwdVisible = false;
        var eyeBtn = new Button
        {
            Width = 30,
            Height = 28,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 4, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = CreateIconText(FluentIcons.EyeRegular, 14, ResolveSecondaryTextBrush())
        };
        eyeBtn.Click += (_, _) =>
        {
            isPwdVisible = !isPwdVisible;
            passwordBox.PasswordChar = isPwdVisible ? '\0' : '•';
            eyeBtn.Content = CreateIconText(
                isPwdVisible ? FluentIcons.EyeOffRegular : FluentIcons.EyeRegular,
                14,
                ResolveSecondaryTextBrush());
        };
        passwordBox.InnerRightContent = eyeBtn;

        var rememberCheck = new CheckBox
        {
            Content = "在此教室终端保持登录",
            IsChecked = true,
            FontSize = 12
        };

        var forgotBtn = new Button
        {
            Padding = new Thickness(4, 2),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = new TextBlock
            {
                Text = "忘记密码？",
                FontSize = 12,
                Foreground = ResolveAccentTextBrush()
            }
        };
        forgotBtn.Click += (_, _) => ShowNotice("ASKCLOUD 问云云端账户系统正在筹备上线，届时支持自助找回与教室扫码授权。");

        var signInBtn = new Button
        {
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Height = 36,
            CornerRadius = new CornerRadius(6),
            Content = new TextBlock
            {
                Text = "登录 ASKCLOUD 问云",
                FontSize = 13.5,
                FontWeight = FontWeight.SemiBold
            }
        };
        signInBtn.Click += (_, _) =>
        {
            var id = (accountBox.Text ?? string.Empty).Trim();
            var pwd = passwordBox.Text ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(pwd))
            {
                ShowNotice("请输入 ASKCLOUD 账号与密码后再试。");
                return;
            }

            ShowNotice($"已收到「{id}」的登录请求：ASKCLOUD 问云云端服务暂未开放公测，当前将继续以您的本地账户（UID {CurrentSettings.AccountUid}）离线运行。");
        };

        var useLocalBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Height = 34,
            CornerRadius = new CornerRadius(6),
            Content = new TextBlock
            {
                Text = "继续使用本地账户（已启用）",
                FontSize = 12.5,
                Foreground = ResolveSecondaryTextBrush()
            }
        };
        useLocalBtn.Click += (_, _) =>
        {
            ShowNotice($"当前已启用本地账户「{CurrentSettings.AccountUsername}」（UID {CurrentSettings.AccountUid}），可在下方自由修改资料与裁切头像。");
        };

        var rightPwdPanel = new StackPanel
        {
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 6),
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "账号密码登录",
                            FontSize = 14.5,
                            FontWeight = FontWeight.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        SetCol(CreateStatusPill("ASKCLOUD 问云", Color.Parse("#FF0EA5E9"), showDot: false), 1)
                    }
                },
                accountBox,
                passwordBox,
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        rememberCheck,
                        SetCol(forgotBtn, 1)
                    }
                },
                signInBtn,
                useLocalBtn
            }
        };

        var splitGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("1*,Auto,1.3*"),
            Children =
            {
                leftQrPanel,
                SetCol(midDivider, 1),
                SetCol(rightPwdPanel, 2)
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                splitGrid,
                feedbackBanner
            }
        });
    }

    private Border BuildLocalAccountEditorCard(InkGlideSettings s, bool hasAvatar)
    {
        var usernameBox = new TextBox
        {
            Text = s.AccountUsername,
            PlaceholderText = "输入显示名称（例如：高三一班讲台 / 张老师）",
            MaxLength = 24
        };

        var uidBox = new TextBox
        {
            Text = s.AccountUid,
            PlaceholderText = "默认自动分配 8 位数字，可自定义",
            MaxLength = 24
        };

        var randomUidBtn = new Button
        {
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6),
            Content = CreateIconLabel(FluentIcons.ArrowSyncRegular, "随机生成", 12.5)
        };
        ToolTip.SetTip(randomUidBtn, "重新生成默认 8 位数字 UID");
        randomUidBtn.Click += (_, _) => uidBox.Text = InkGlideSettings.GenerateDefaultAccountUid();

        var signatureBox = new TextBox
        {
            Text = s.AccountSignature,
            PlaceholderText = "选填：教室位置或个人签名（例如：教学楼 302 室）",
            MaxLength = 48
        };

        var statusText = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveSecondaryTextBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };

        var pickAvatarBtn = new Button
        {
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6),
            Content = CreateIconLabel(FluentIcons.CropRegular, "选择并裁切头像", 13)
        };
        pickAvatarBtn.Click += async (_, _) => await PickAndCropAccountAvatarAsync();

        var clearAvatarBtn = new Button
        {
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6),
            IsVisible = hasAvatar,
            Content = "恢复默认头像"
        };
        clearAvatarBtn.Click += (_, _) =>
        {
            SaveSetting("account.avatarPath", m => m.AccountAvatarPath = string.Empty, rebuildPage: true);
            UpdateAccountCardVisual();
        };

        var saveBtn = new Button
        {
            Classes = { "accent" },
            Padding = new Thickness(16, 7),
            CornerRadius = new CornerRadius(6),
            Content = new TextBlock { Text = "保存本地资料", FontSize = 13, FontWeight = FontWeight.SemiBold }
        };
        saveBtn.Click += (_, _) =>
        {
            var nextName = (usernameBox.Text ?? string.Empty).Trim();
            var nextUid = (uidBox.Text ?? string.Empty).Trim();
            var nextSig = (signatureBox.Text ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(nextName))
            {
                statusText.Text = "用户名不能为空。";
                return;
            }

            if (string.IsNullOrWhiteSpace(nextUid))
            {
                nextUid = InkGlideSettings.GenerateDefaultAccountUid();
                uidBox.Text = nextUid;
            }
            else if (nextUid.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_' && ch != '-'))
            {
                statusText.Text = "UID 仅支持数字、字母、下划线或短横线。";
                return;
            }

            SaveSetting("account.profile", m =>
            {
                m.AccountMode = "local";
                m.AccountUsername = nextName;
                m.AccountUid = nextUid;
                m.AccountSignature = nextSig;
            }, rebuildPage: true);

            UpdateAccountCardVisual();
            _ = App.CurrentApp.Notifications.NotifyAsync(
                "本地账户资料已更新",
                $"{nextName} · UID {nextUid}",
                Services.InkGlideNotificationSeverity.Success,
                2200);
        };

        var uidRow = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,8,Auto"),
            Children =
            {
                uidBox,
                SetCol(randomUidBtn, 2)
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                BuildLabeledFormField("用户名", "将显示在设置中心左上角与本地终端名片中。", usernameBox),
                BuildLabeledFormField("账户 UID", "默认自动分配，支持自由修改；将作为本机终端身份与后续云端同步标识。", uidRow),
                BuildLabeledFormField("教室 / 备注（选填）", "用于区分不同教室大屏或个人终端。", signatureBox),
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Margin = new Thickness(0, 4, 0, 0),
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children = { pickAvatarBtn, clearAvatarBtn, statusText }
                        },
                        SetCol(saveBtn, 1)
                    }
                }
            }
        });
    }

    private StackPanel BuildLabeledFormField(string label, string hint, Control input) => new()
    {
        Spacing = 5,
        Children =
        {
            new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("Auto,10,*"),
                Children =
                {
                    new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                    SetCol(new TextBlock
                    {
                        Text = hint,
                        FontSize = 11.5,
                        Foreground = ResolveSecondaryTextBrush(),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    }, 2)
                }
            },
            input
        }
    };

    private async Task PickAndCropAccountAvatarAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择账户头像图片",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("图片文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }
            ]
        });

        var picked = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(picked) || !File.Exists(picked))
        {
            return;
        }

        // 复用现有交互式圆形头像裁切对话框，不重复造轮子
        var avatarCacheDir = Path.Combine(App.CurrentApp.Paths.DataDirectory, "account");
        var cropDialog = new AvatarCropDialog(picked, avatarCacheDir, CurrentSettings.AccountUsername);
        var croppedPath = await cropDialog.ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(croppedPath) || !File.Exists(croppedPath))
        {
            return;
        }

        SaveSetting("account.avatarPath", m => m.AccountAvatarPath = croppedPath, rebuildPage: true);
        UpdateAccountCardVisual();
        _ = App.CurrentApp.Notifications.NotifyAsync(
            "本地账户头像已更新",
            severity: Services.InkGlideNotificationSeverity.Success,
            durationMs: 2000);
    }

    private async Task CopyAccountUidAsync(string uid)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(uid);
                _ = App.CurrentApp.Notifications.NotifyAsync(
                    $"已复制账户 UID：{uid}",
                    severity: Services.InkGlideNotificationSeverity.Success,
                    durationMs: 1800);
            }
        }
        catch
        {
            // 忽略剪贴板占用异常。
        }
    }

    private static Bitmap? TryLoadBitmapSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes, writable: false);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// ASKCLOUD 问云扫码登录矢量二维码展示控件（标准三定位符矩阵结构 + 中心云标徽章）。
/// </summary>
internal sealed class AskCloudQrPreviewControl : Control
{
    public static readonly StyledProperty<int> SeedProperty =
        AvaloniaProperty.Register<AskCloudQrPreviewControl, int>(nameof(Seed), 202601);

    static AskCloudQrPreviewControl()
    {
        AffectsRender<AskCloudQrPreviewControl>(SeedProperty);
    }

    public int Seed { get => GetValue(SeedProperty); set => SetValue(SeedProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 48) return;

        const int grid = 21;
        var cell = size / grid;
        var ox = (Bounds.Width - size) * 0.5;
        var oy = (Bounds.Height - size) * 0.5;
        var darkBrush = new SolidColorBrush(Color.Parse("#FF18181B"));

        void DrawFinder(int r0, int c0)
        {
            context.DrawRectangle(darkBrush, null, new Rect(ox + c0 * cell, oy + r0 * cell, 7 * cell, 7 * cell), cell * 0.6, cell * 0.6);
            context.DrawRectangle(Brushes.White, null, new Rect(ox + (c0 + 1) * cell, oy + (r0 + 1) * cell, 5 * cell, 5 * cell), cell * 0.35, cell * 0.35);
            context.DrawRectangle(darkBrush, null, new Rect(ox + (c0 + 2) * cell, oy + (r0 + 2) * cell, 3 * cell, 3 * cell), cell * 0.25, cell * 0.25);
        }

        DrawFinder(0, 0);
        DrawFinder(0, grid - 7);
        DrawFinder(grid - 7, 0);

        var rng = new Random(Seed);
        for (var r = 0; r < grid; r++)
        {
            for (var c = 0; c < grid; c++)
            {
                var inTopLeft = r < 8 && c < 8;
                var inTopRight = r < 8 && c >= grid - 8;
                var inBottomLeft = r >= grid - 8 && c < 8;
                var inCenterLogo = r is >= 8 and <= 12 && c is >= 8 and <= 12;
                if (inTopLeft || inTopRight || inBottomLeft || inCenterLogo) continue;

                var isTiming = (r == 6 && c % 2 == 0) || (c == 6 && r % 2 == 0);
                if (isTiming || rng.Next(100) < 46)
                {
                    context.DrawRectangle(darkBrush, null, new Rect(ox + c * cell + 0.4, oy + r * cell + 0.4, cell - 0.8, cell - 0.8), 1.2, 1.2);
                }
            }
        }

        // 中心 ASKCLOUD 云盾小徽章
        var centerBox = new Rect(ox + 8 * cell, oy + 8 * cell, 5 * cell, 5 * cell);
        context.DrawRectangle(Brushes.White, null, centerBox, 5, 5);
        var accentBox = centerBox.Deflate(2.5);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#FF0078D4")), null, accentBox, 4, 4);
        var tf = new Typeface(ClassIsland.Suite.Ui.SuiteUiResources.FluentIconsFontFamily);
        var ft = new FormattedText(FluentIcons.CloudFilled, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, accentBox.Width * 0.58, Brushes.White);
        context.DrawText(ft, new Point(accentBox.Center.X - ft.Width * 0.5, accentBox.Center.Y - ft.Height * 0.5));
    }
}
