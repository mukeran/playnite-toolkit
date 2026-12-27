using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace PlayniteToolkit.Tests
{
    public sealed class SettingsAndUiTests
    {
        [Fact]
        public void ToolkitSettings_Defaults_And_ISettings_EditLifecycle()
        {
            var settings = new ToolkitSettings();
            Assert.True(settings.EnableMultilingualDisplay);
            Assert.True(settings.EnableCrossPlatformMerge);
            Assert.True(settings.EnablePsnTrophyStrictMatch);
            Assert.True(settings.EnableAutoBeatenTracker);
            Assert.True(settings.ShowBeatenBadge);
            Assert.True(settings.EnableCustomGroupOrder);

            // Display & page control defaults
            Assert.True(settings.ShowMergeSidebarItem);
            Assert.True(settings.ShowPs5SidebarItem);
            Assert.False(settings.CompactManagerRows);
            Assert.Equal("Playtime", settings.MergeSortMode);
            Assert.Equal("Size", settings.Ps5InstalledSortMode);
            Assert.False(settings.Ps5InstalledOnlyInLibrary);
            Assert.False(settings.Ps5UninstalledDownloadableOnly);

            var vm = new ToolkitSettingsViewModel(null, settings);

            vm.BeginEdit();
            vm.Settings.EnableMultilingualDisplay = false;
            vm.Settings.EnablePsnTrophyStrictMatch = false;
            vm.Settings.ShowMergeSidebarItem = false;
            vm.Settings.CompactManagerRows = true;
            vm.Settings.MergeSortMode = "Score";
            vm.Settings.Ps5InstalledSortMode = "Name";
            vm.Settings.Ps5InstalledOnlyInLibrary = true;
            vm.Settings.AutoMergeThreshold = 50;

            List<string> errors;
            Assert.False(vm.VerifySettings(out errors));
            Assert.NotNull(errors);
            Assert.True(errors.Count >= 1);

            vm.CancelEdit();
            Assert.True(vm.Settings.EnableMultilingualDisplay);
            Assert.True(vm.Settings.EnablePsnTrophyStrictMatch);
            Assert.True(vm.Settings.ShowMergeSidebarItem);
            Assert.False(vm.Settings.CompactManagerRows);
            Assert.Equal("Playtime", vm.Settings.MergeSortMode);
            Assert.Equal("Size", vm.Settings.Ps5InstalledSortMode);
            Assert.False(vm.Settings.Ps5InstalledOnlyInLibrary);
            Assert.Equal(95, vm.Settings.AutoMergeThreshold);

            vm.BeginEdit();
            vm.Settings.ShowBeatenBadge = false;
            vm.Settings.ShowMergeSidebarItem = false;
            vm.Settings.CompactManagerRows = true;
            vm.Settings.MergeSortMode = "Name";
            vm.Settings.Ps5InstalledSortMode = "Drive";
            vm.Settings.Ps5UninstalledDownloadableOnly = true;
            vm.Settings.AutoMergeThreshold = 90;
            Assert.True(vm.VerifySettings(out errors));
            vm.EndEdit();

            Assert.False(vm.Settings.ShowBeatenBadge);
            Assert.False(vm.Settings.ShowMergeSidebarItem);
            Assert.True(vm.Settings.CompactManagerRows);
            Assert.Equal("Name", vm.Settings.MergeSortMode);
            Assert.Equal("Drive", vm.Settings.Ps5InstalledSortMode);
            Assert.True(vm.Settings.Ps5UninstalledDownloadableOnly);
            Assert.Equal(90, vm.Settings.AutoMergeThreshold);

            // Normalize restores invalid sort strings to defaults
            vm.Settings.MergeSortMode = "";
            vm.Settings.Ps5InstalledSortMode = "   ";
            vm.Settings.Normalize();
            Assert.Equal("Playtime", vm.Settings.MergeSortMode);
            Assert.Equal("Size", vm.Settings.Ps5InstalledSortMode);
        }

        [Fact]
        public void AllViews_ConstructCleanly_WithVirtualizedLists()
        {
            StaTestRunner.Run(() =>
            {
                var settings = new ToolkitSettings();
                var vm = new ToolkitSettingsViewModel(null, settings);

                var settingsView = new ToolkitSettingsView(vm);
                Assert.NotNull(settingsView.Content);

                var mergeView = new MergeManagerView(null);
                Assert.NotNull(mergeView.Content);

                var ps5View = new Ps5ManagerView(null);
                Assert.NotNull(ps5View.Content);

                var beatenAuditView = new BeatenAuditView(null, null, null, 0);
                Assert.NotNull(beatenAuditView.Content);

                ItemsControl vList = ToolkitUi.CreateVirtualizedList(null);
                Assert.True(VirtualizingPanel.GetIsVirtualizing(vList));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(vList));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(vList));

                // Verify PS5 row icon placeholder collapses synchronously when local icon resolves
                string tmpPng = Path.Combine(Path.GetTempPath(), "ptk_icon_" + Guid.NewGuid().ToString("N") + ".png");
                try
                {
                    // Valid 1x1 transparent PNG
                    byte[] png1x1 = Convert.FromBase64String(
                        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");
                    File.WriteAllBytes(tmpPng, png1x1);

                    var withIcon = new Ps5ManagerView.InstalledRowVm(ps5View, tmpPng, null);
                    Assert.Equal(Visibility.Collapsed, withIcon.PlaceholderVisibility);
                    Assert.NotNull(withIcon.IconImage);

                    var withoutIcon = new Ps5ManagerView.InstalledRowVm(ps5View, null, null);
                    Assert.Equal(Visibility.Visible, withoutIcon.PlaceholderVisibility);
                    Assert.Null(withoutIcon.IconImage);
                }
                finally
                {
                    try { if (File.Exists(tmpPng)) File.Delete(tmpPng); } catch { }
                }
            });
        }
    }
}
