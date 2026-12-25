using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using TsuruLauncher.Services.Animation;

namespace TsuruLauncher.Controls
{
    public sealed class PaletteCommandItem
    {
        public string Icon { get; init; } = "⚡";
        public string Title { get; init; } = string.Empty;
        public string Subtitle { get; init; } = string.Empty;
        public string Category { get; init; } = "快捷操作";
        public string Keywords { get; init; } = string.Empty;
        public Action Execute { get; init; } = () => { };
    }

    public partial class CommandPaletteOverlay : UserControl
    {
        private List<PaletteCommandItem> _allItems = new();
        private bool _isOpen;

        public bool IsOpen => _isOpen;

        public CommandPaletteOverlay()
        {
            InitializeComponent();
        }

        public void Open(List<PaletteCommandItem> items)
        {
            _allItems = items ?? new List<PaletteCommandItem>();
            _isOpen = true;

            Visibility = Visibility.Visible;
            IsHitTestVisible = true;
            SearchInput.Text = string.Empty;
            ApplyFilter(string.Empty);

            RootBackdrop.BeginAnimation(OpacityProperty, null);
            CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
            CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
            CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);

            if (PageTransition.AnimationsEnabled)
            {
                RootBackdrop.Opacity = 0;
                CardScale.ScaleX = 0.94;
                CardScale.ScaleY = 0.94;
                CardTranslate.Y = -14;

                RootBackdrop.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, AxolotlMotion.Ms(160)) { EasingFunction = AxolotlMotion.EaseOut });
                CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.94, 1.0, AxolotlMotion.Ms(240)) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
                CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.94, 1.0, AxolotlMotion.Ms(240)) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
                CardTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new DoubleAnimation(-14, 0, AxolotlMotion.Ms(240)) { EasingFunction = AxolotlMotion.LiquidSpringSnappy });
            }
            else
            {
                RootBackdrop.Opacity = 1;
                CardScale.ScaleX = 1;
                CardScale.ScaleY = 1;
                CardTranslate.Y = 0;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                SearchInput.Focus();
                Keyboard.Focus(SearchInput);
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        public void Close()
        {
            if (!_isOpen) return;
            _isOpen = false;
            IsHitTestVisible = false;

            if (!PageTransition.AnimationsEnabled)
            {
                RootBackdrop.Opacity = 0;
                Visibility = Visibility.Collapsed;
                return;
            }

            var fadeOut = new DoubleAnimation(RootBackdrop.Opacity, 0, AxolotlMotion.Ms(140))
            {
                EasingFunction = AxolotlMotion.EaseOut
            };
            fadeOut.Completed += (_, __) =>
            {
                if (!_isOpen)
                {
                    RootBackdrop.BeginAnimation(OpacityProperty, null);
                    RootBackdrop.Opacity = 0;
                    Visibility = Visibility.Collapsed;
                }
            };
            RootBackdrop.BeginAnimation(OpacityProperty, fadeOut);
            CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                new DoubleAnimation(CardScale.ScaleX, 0.96, AxolotlMotion.Ms(140)) { EasingFunction = AxolotlMotion.EaseOut });
            CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
                new DoubleAnimation(CardScale.ScaleY, 0.96, AxolotlMotion.Ms(140)) { EasingFunction = AxolotlMotion.EaseOut });
        }

        private void ApplyFilter(string raw)
        {
            string q = (raw ?? string.Empty).Trim();
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(raw) ? Visibility.Visible : Visibility.Collapsed;

            List<PaletteCommandItem> filtered;
            if (string.IsNullOrEmpty(q))
            {
                filtered = _allItems.Take(20).ToList();
            }
            else
            {
                var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                filtered = _allItems.Where(item =>
                {
                    string haystack = $"{item.Title} {item.Subtitle} {item.Category} {item.Keywords}";
                    return tokens.All(t => haystack.Contains(t, StringComparison.OrdinalIgnoreCase));
                }).Take(20).ToList();
            }

            CommandList.ItemsSource = filtered;
            if (filtered.Count > 0)
            {
                CommandList.SelectedIndex = 0;
                EmptyHint.Visibility = Visibility.Collapsed;
            }
            else
            {
                EmptyHint.Visibility = Visibility.Visible;
            }
            ResultCountText.Text = $"{filtered.Count} 项可用";
        }

        private void SearchInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter(SearchInput.Text);
        }

        private void SearchInput_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Down)
            {
                if (CommandList.Items.Count > 0)
                {
                    int next = (CommandList.SelectedIndex + 1) % CommandList.Items.Count;
                    CommandList.SelectedIndex = next;
                    CommandList.ScrollIntoView(CommandList.SelectedItem);
                }
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Up)
            {
                if (CommandList.Items.Count > 0)
                {
                    int prev = CommandList.SelectedIndex <= 0 ? CommandList.Items.Count - 1 : CommandList.SelectedIndex - 1;
                    CommandList.SelectedIndex = prev;
                    CommandList.ScrollIntoView(CommandList.SelectedItem);
                }
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter)
            {
                ExecuteSelected();
                e.Handled = true;
            }
        }

        private void CommandList_MouseUp(object sender, MouseButtonEventArgs e)
        {
            ExecuteSelected();
        }

        private void ExecuteSelected()
        {
            if (CommandList.SelectedItem is PaletteCommandItem item)
            {
                Close();
                try { item.Execute?.Invoke(); } catch { }
            }
        }

        private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            Close();
            e.Handled = true;
        }

        private void PaletteCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
        }
    }
}
