using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TsuruLauncher.Services.Animation;
using TsuruLauncher.ViewModels;

namespace TsuruLauncher.Views
{
    public partial class LoaderSelectionPage : Page
    {
        public LoaderSelectionViewModel VM => (LoaderSelectionViewModel)DataContext;

        public LoaderSelectionPage(Models.DownloadableVersion version)
        {
            InitializeComponent();
            DataContext = new LoaderSelectionViewModel();
            VM.Initialize(version);
            VM.PropertyChanged += VM_PropertyChanged;
            Loaded += LoaderSelectionPage_Loaded;
            Unloaded += (_, __) => VM.PropertyChanged -= VM_PropertyChanged;
        }

        private void LoaderSelectionPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (LoaderPanel != null)
            {
                PageTransition.PlayStaggeredIn(LoaderPanel, staggerMs: 55);
            }
        }

        private void VM_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(LoaderSelectionViewModel.ForgeExpanded):
                    TogglePanel(ForgeExpandPanel, VM.ForgeExpanded);
                    break;
                case nameof(LoaderSelectionViewModel.FabricExpanded):
                    TogglePanel(FabricExpandPanel, VM.FabricExpanded);
                    break;
                case nameof(LoaderSelectionViewModel.OptifineExpanded):
                    TogglePanel(OptifineExpandPanel, VM.OptifineExpanded);
                    break;
                // 异步拉取完加载器版本后重新测高展开，彻底解决首次展开被锁在 18px 的问题
                case nameof(LoaderSelectionViewModel.IsForgeLoading) when !VM.IsForgeLoading && VM.ForgeExpanded:
                    ScheduleRemeasure(ForgeExpandPanel);
                    break;
                case nameof(LoaderSelectionViewModel.IsFabricLoading) when !VM.IsFabricLoading && VM.FabricExpanded:
                    ScheduleRemeasure(FabricExpandPanel);
                    break;
                case nameof(LoaderSelectionViewModel.IsOptifineLoading) when !VM.IsOptifineLoading && VM.OptifineExpanded:
                    ScheduleRemeasure(OptifineExpandPanel);
                    break;
                case nameof(LoaderSelectionViewModel.ForgeFilterText) when VM.ForgeExpanded:
                    ScheduleRemeasure(ForgeExpandPanel);
                    break;
                case nameof(LoaderSelectionViewModel.FabricFilterText) when VM.FabricExpanded:
                    ScheduleRemeasure(FabricExpandPanel);
                    break;
                case nameof(LoaderSelectionViewModel.OptifineFilterText) when VM.OptifineExpanded:
                    ScheduleRemeasure(OptifineExpandPanel);
                    break;
            }
        }

        private void ScheduleRemeasure(FrameworkElement? panel)
        {
            if (panel == null) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => AnimateExpandHeight(panel, expand: true)));
        }

        private static void TogglePanel(FrameworkElement? panel, bool expand)
        {
            if (panel == null) return;
            PageTransition.PlayExpandCollapse(panel, expand);
            AnimateExpandHeight(panel, expand);
        }

        private static void AnimateExpandHeight(FrameworkElement panel, bool expand)
        {
            try
            {
                double current = double.IsNaN(panel.ActualHeight) ? 0 : panel.ActualHeight;
                double target = 0;
                if (expand)
                {
                    panel.BeginAnimation(FrameworkElement.MaxHeightProperty, null);
                    panel.MaxHeight = double.PositiveInfinity;
                    panel.Measure(new Size(
                        panel.ActualWidth > 0 ? panel.ActualWidth : 780,
                        double.PositiveInfinity));
                    target = Math.Max(48, Math.Min(340, panel.DesiredSize.Height));
                    panel.MaxHeight = current;
                }

                panel.BeginAnimation(FrameworkElement.MaxHeightProperty,
                    new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(expand ? 260 : 200))
                    {
                        EasingFunction = AxolotlMotion.EaseInOut,
                    });
            }
            catch { }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (NavigationService?.CanGoBack == true)
                NavigationService.GoBack();
            else if (Application.Current.MainWindow is MainWindow mw)
                mw.RootFrame.Navigate(new DownloadPage());
        }

        private void MinimizeDownload_Click(object sender, RoutedEventArgs e)
        {
            if (Application.Current.MainWindow is MainWindow mw)
                mw.RootFrame.Navigate(new DownloadManagerPage());
        }
    }
}
