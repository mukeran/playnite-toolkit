using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public static class EditMultilingualNameDialog
    {
        public static void Show(PlayniteToolkitPlugin plugin, Game game)
        {
            if (plugin == null || game == null || plugin.PlayniteApi == null)
            {
                return;
            }

            GameNameEntry existing = plugin.Store.ResolveEntry(game);
            var cts = new CancellationTokenSource();

            var options = new WindowCreationOptions
            {
                ShowMinimizeButton = false,
                ShowMaximizeButton = false,
                ShowCloseButton = true
            };

            Window window = plugin.PlayniteApi.Dialogs.CreateWindow(options);
            window.Title = "编辑多语言名称 / 别名";
            window.Width = 500;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            try
            {
                Window owner = plugin.PlayniteApi.Dialogs.GetCurrentAppWindow();
                if (owner != null) window.Owner = owner;
            }
            catch { }

            window.Closed += delegate
            {
                try
                {
                    cts.Cancel();
                    cts.Dispose();
                }
                catch { }
            };

            var root = new StackPanel
            {
                Margin = new Thickness(18, 14, 18, 16),
                Background = Brushes.Transparent
            };

            string primaryName = NameUtils.GetPrimaryDisplayName(game.Name, existing);
            string rawGameName = NameUtils.TrimOrNull(game.Name) ?? string.Empty;
            string headerText = (!string.IsNullOrEmpty(rawGameName) && !string.Equals(primaryName, rawGameName, StringComparison.Ordinal))
                ? (primaryName + "  (" + rawGameName + ")")
                : primaryName;
            root.Children.Add(ToolkitUi.CreateTitle(headerText, 15));

            var hintBlock = ToolkitUi.CreateMutedHint("默认显示英文主标题 + 中文副标题，可勾选同步更新 Playnite 游戏主名。");
            hintBlock.Margin = new Thickness(0, 3, 0, 12);
            root.Children.Add(hintBlock);

            root.Children.Add(CreateFieldLabel("中文名"));
            TextBox zhBox = CreateInputBox(existing != null ? existing.ZhName : string.Empty);
            root.Children.Add(zhBox);

            root.Children.Add(CreateFieldLabel("英文名"));
            TextBox enBox = CreateInputBox(existing != null ? existing.EnName : string.Empty);
            root.Children.Add(enBox);

            root.Children.Add(CreateFieldLabel("自定义别名（逗号分隔，例如：黑猴, 悟空, bmw）"));
            string existingAliases = (existing != null && existing.Aliases != null && existing.Aliases.Count > 0)
                ? string.Join(", ", existing.Aliases.ToArray())
                : string.Empty;
            TextBox aliasBox = CreateInputBox(existingAliases);
            root.Children.Add(aliasBox);

            CheckBox syncGameNameCheck = ToolkitUi.CreateCheckBox("保存时同步将英文名写入游戏主名 (Game.Name)", null);
            syncGameNameCheck.IsChecked = true;
            syncGameNameCheck.Margin = new Thickness(0, 2, 0, 6);
            root.Children.Add(syncGameNameCheck);

            var statusBlock = ToolkitUi.CreateLabel(string.Empty, true);
            statusBlock.FontSize = 11.5;
            statusBlock.MinHeight = 16;
            statusBlock.TextWrapping = TextWrapping.Wrap;
            statusBlock.Margin = new Thickness(0, 2, 0, 12);
            if (existing != null && !string.IsNullOrEmpty(existing.Source))
            {
                statusBlock.Text = "当前来源: " + existing.Source + (existing.Manual ? " (已手动锁定)" : "");
            }
            root.Children.Add(statusBlock);

            var buttonGrid = new Grid();
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button fetchBtn = ToolkitUi.CreateButton("在线自动匹配", ToolkitButtonTone.Default, false);
            Grid.SetColumn(fetchBtn, 0);
            buttonGrid.Children.Add(fetchBtn);

            Button saveBtn = ToolkitUi.CreateButton("保存", ToolkitButtonTone.Primary, false);
            saveBtn.IsDefault = true;
            saveBtn.MinWidth = 78;
            saveBtn.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(saveBtn, 2);
            buttonGrid.Children.Add(saveBtn);

            Button cancelBtn = ToolkitUi.CreateButton("取消", ToolkitButtonTone.Default, false);
            cancelBtn.IsCancel = true;
            cancelBtn.MinWidth = 72;
            Grid.SetColumn(cancelBtn, 3);
            buttonGrid.Children.Add(cancelBtn);

            root.Children.Add(buttonGrid);

            fetchBtn.Click += delegate
            {
                fetchBtn.IsEnabled = false;
                saveBtn.IsEnabled = false;
                ToolkitUi.BindTextMuted(statusBlock);
                statusBlock.Text = "正在从 Steam / Wikidata 查询...";

                Task.Run(async delegate
                {
                    GameNameEntry fetched = null;
                    string errorMsg = null;
                    try
                    {
                        fetched = await BilingualNameFetcher.FetchForGameAsync(game, cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errorMsg = ex.Message;
                    }

                    if (cts.IsCancellationRequested) return;

                    try
                    {
                        await window.Dispatcher.InvokeAsync(new Action(delegate
                        {
                            fetchBtn.IsEnabled = true;
                            saveBtn.IsEnabled = true;

                            if (!string.IsNullOrEmpty(errorMsg))
                            {
                                ToolkitUi.BindToneForeground(statusBlock, ToolkitPillTone.Warning);
                                statusBlock.Text = "在线查询失败: " + errorMsg;
                                return;
                            }

                            if (fetched == null || (string.IsNullOrEmpty(fetched.ZhName) && string.IsNullOrEmpty(fetched.EnName)))
                            {
                                ToolkitUi.BindToneForeground(statusBlock, ToolkitPillTone.Warning);
                                statusBlock.Text = "未找到在线匹配结果，可手动填写。";
                                return;
                            }

                            if (!string.IsNullOrEmpty(fetched.ZhName)) zhBox.Text = fetched.ZhName;
                            if (!string.IsNullOrEmpty(fetched.EnName)) enBox.Text = fetched.EnName;

                            ToolkitUi.BindToneForeground(statusBlock, ToolkitPillTone.Success);
                            statusBlock.Text = "在线匹配成功 (来源: " + (fetched.Source ?? "online") + ")，请确认后保存。";
                        })).Task.ConfigureAwait(false);
                    }
                    catch (TaskCanceledException) { }
                });
            };

            saveBtn.Click += delegate
            {
                var updated = new GameNameEntry
                {
                    ZhName = NameUtils.TrimOrNull(zhBox.Text),
                    EnName = NameUtils.TrimOrNull(enBox.Text),
                    Aliases = NameUtils.ParseAliases(aliasBox.Text),
                    Source = "manual",
                    Manual = true
                };

                try
                {
                    plugin.Store.SaveManualEntry(game, updated);
                    if (syncGameNameCheck.IsChecked == true && !string.IsNullOrEmpty(updated.EnName))
                    {
                        plugin.SyncSingleGameNameToEnglish(game, updated.EnName);
                    }
                    plugin.NotifyNamesUpdated();
                    window.DialogResult = true;
                    window.Close();
                }
                catch (Exception ex)
                {
                    ToolkitUi.BindToneForeground(statusBlock, ToolkitPillTone.Danger);
                    statusBlock.Text = "保存失败: " + ex.Message;
                }
            };

            cancelBtn.Click += delegate
            {
                window.DialogResult = false;
                window.Close();
            };

            window.Content = root;
            window.ShowDialog();
        }

        private static TextBlock CreateFieldLabel(string text)
        {
            TextBlock tb = ToolkitUi.CreateLabel(text, true);
            tb.FontSize = 12;
            tb.Margin = new Thickness(0, 0, 0, 4);
            return tb;
        }

        private static TextBox CreateInputBox(string initialText)
        {
            return new TextBox
            {
                Text = initialText ?? string.Empty,
                Padding = new Thickness(7, 5, 7, 5),
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10)
            };
        }
    }
}
