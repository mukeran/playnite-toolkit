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
            window.Title = Loc.Get("LOCPlayniteToolkit_EditName_Title", "Edit Multilingual Name / Aliases");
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

            string activeLang = plugin.Store != null ? plugin.Store.ActiveLanguage : "en_US";
            bool isEnglishUi = NameLocaleHelper.IsEnglish(activeLang);

            string primaryName = NameUtils.GetPrimaryDisplayName(game.Name, existing);
            string rawGameName = NameUtils.TrimOrNull(game.Name) ?? string.Empty;
            string headerText = (!string.IsNullOrEmpty(rawGameName) && !string.Equals(primaryName, rawGameName, StringComparison.Ordinal))
                ? (primaryName + "  (" + rawGameName + ")")
                : primaryName;
            root.Children.Add(ToolkitUi.CreateTitle(headerText, 15));

            var hintBlock = ToolkitUi.CreateMutedHint(isEnglishUi
                ? Loc.Get("LOCPlayniteToolkit_EditName_HintEn", "English UI displays a single English title; custom aliases still work in global search.")
                : Loc.Get("LOCPlayniteToolkit_EditName_Hint", "Displays English primary title with a localized subtitle for the current Playnite language."));
            hintBlock.Margin = new Thickness(0, 3, 0, 12);
            root.Children.Add(hintBlock);

            TextBox locBox = null;
            if (!isEnglishUi)
            {
                string locLabel = NameLocaleHelper.IsSimplifiedChinese(activeLang)
                    ? Loc.Get("LOCPlayniteToolkit_EditName_ZhLabel", "Chinese Name")
                    : Loc.Format("LOCPlayniteToolkit_EditName_LocalizedLabelFormat", "Localized Name ({0})", activeLang);
                root.Children.Add(CreateFieldLabel(locLabel));
                locBox = CreateInputBox(existing != null ? NameLocaleHelper.GetLocalizedName(existing, activeLang) : string.Empty);
                root.Children.Add(locBox);
            }

            root.Children.Add(CreateFieldLabel(Loc.Get("LOCPlayniteToolkit_EditName_EnLabel", "English Name")));
            TextBox enBox = CreateInputBox(existing != null ? existing.EnName : string.Empty);
            root.Children.Add(enBox);

            root.Children.Add(CreateFieldLabel(Loc.Get("LOCPlayniteToolkit_EditName_AliasLabel", "Custom Aliases (comma-separated)")));
            string existingAliases = (existing != null && existing.Aliases != null && existing.Aliases.Count > 0)
                ? string.Join(", ", existing.Aliases.ToArray())
                : string.Empty;
            TextBox aliasBox = CreateInputBox(existingAliases);
            root.Children.Add(aliasBox);

            CheckBox syncGameNameCheck = ToolkitUi.CreateCheckBox(Loc.Get("LOCPlayniteToolkit_EditName_SyncGameName", "Write English name to Game.Name on save"), null);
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
                string lockSuffix = existing.Manual ? Loc.Get("LOCPlayniteToolkit_EditName_LockedSuffix", " (locked)") : string.Empty;
                statusBlock.Text = Loc.Format("LOCPlayniteToolkit_EditName_SourceFormat", "Source: {0}{1}", existing.Source, lockSuffix);
            }
            root.Children.Add(statusBlock);

            var buttonGrid = new Grid();
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            buttonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Button fetchBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_EditName_BtnFetch", "Auto-Match Online"), ToolkitButtonTone.Default, false);
            Grid.SetColumn(fetchBtn, 0);
            buttonGrid.Children.Add(fetchBtn);

            Button saveBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Common_Save", "Save"), ToolkitButtonTone.Primary, false);
            saveBtn.IsDefault = true;
            saveBtn.MinWidth = 78;
            saveBtn.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(saveBtn, 2);
            buttonGrid.Children.Add(saveBtn);

            Button cancelBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Common_Cancel", "Cancel"), ToolkitButtonTone.Default, false);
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
                statusBlock.Text = Loc.Get("LOCPlayniteToolkit_EditName_StatusFetching", "Querying Steam / Wikidata...");

                Task.Run(async delegate
                {
                    GameNameEntry fetched = null;
                    string errorMsg = null;
                    try
                    {
                        fetched = await BilingualNameFetcher.FetchForGameAsync(game, activeLang, cts.Token).ConfigureAwait(false);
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
                                statusBlock.Text = Loc.Format("LOCPlayniteToolkit_EditName_StatusFetchFail", "Lookup failed: {0}", errorMsg);
                                return;
                            }

                            string fetchedLoc = fetched != null ? NameLocaleHelper.GetLocalizedName(fetched, activeLang) : null;
                            if (fetched == null || (string.IsNullOrEmpty(fetchedLoc) && string.IsNullOrEmpty(fetched.EnName)))
                            {
                                ToolkitUi.BindToneForeground(statusBlock, ToolkitPillTone.Warning);
                                statusBlock.Text = Loc.Get("LOCPlayniteToolkit_EditName_StatusNotFound", "No online match found; fill in manually.");
                                return;
                            }

                            if (locBox != null && !string.IsNullOrEmpty(fetchedLoc)) locBox.Text = fetchedLoc;
                            if (!string.IsNullOrEmpty(fetched.EnName)) enBox.Text = fetched.EnName;

                            ToolkitUi.BindToneForeground(statusBlock, ToolkitPillTone.Success);
                            statusBlock.Text = Loc.Format("LOCPlayniteToolkit_EditName_StatusSuccess", "Match found (source: {0}); review and save.", fetched.Source ?? "online");
                        })).Task.ConfigureAwait(false);
                    }
                    catch (TaskCanceledException) { }
                });
            };

            saveBtn.Click += delegate
            {
                GameNameEntry updated = existing != null ? existing.Clone() : new GameNameEntry();
                updated.EnName = NameUtils.TrimOrNull(enBox.Text);
                if (!isEnglishUi && locBox != null)
                {
                    NameLocaleHelper.SetLocalizedName(updated, activeLang, locBox.Text);
                }
                updated.Aliases = NameUtils.ParseAliases(aliasBox.Text);
                updated.Source = "manual";
                updated.Manual = true;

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
                    statusBlock.Text = Loc.Format("LOCPlayniteToolkit_EditName_StatusSaveFail", "Save failed: {0}", ex.Message);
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
