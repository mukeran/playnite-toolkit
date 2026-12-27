using System.Collections.Generic;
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

            var vm = new ToolkitSettingsViewModel(null, settings);

            vm.BeginEdit();
            vm.Settings.EnableMultilingualDisplay = false;
            vm.Settings.EnablePsnTrophyStrictMatch = false;
            vm.Settings.AutoMergeThreshold = 50;

            List<string> errors;
            Assert.False(vm.VerifySettings(out errors));
            Assert.NotNull(errors);
            Assert.True(errors.Count >= 1);

            vm.CancelEdit();
            Assert.True(vm.Settings.EnableMultilingualDisplay);
            Assert.True(vm.Settings.EnablePsnTrophyStrictMatch);
            Assert.Equal(95, vm.Settings.AutoMergeThreshold);

            vm.BeginEdit();
            vm.Settings.ShowBeatenBadge = false;
            vm.Settings.AutoMergeThreshold = 90;
            Assert.True(vm.VerifySettings(out errors));
            vm.EndEdit();

            Assert.False(vm.Settings.ShowBeatenBadge);
            Assert.Equal(90, vm.Settings.AutoMergeThreshold);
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

                ItemsControl vList = ToolkitUi.CreateVirtualizedList(null);
                Assert.True(VirtualizingPanel.GetIsVirtualizing(vList));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(vList));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(vList));
            });
        }
    }
}
