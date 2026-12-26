using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace WLauncher.App
{
    /// <summary>Плитка-кнопка с иконкой: при наведении зелёное свечение по краям (вместо стандартного голубого).</summary>
    internal static class GlowButton
    {
        public static Button Create(object content)
        {
            var b = new Button
            {
                Content = content,
                Cursor = Cursors.Hand,
                Background = Theme.Panel,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(6),
                FocusVisualStyle = null
            };
            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border), "bd");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            tpl.VisualTree = border;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            Color glow = (Color)ColorConverter.ConvertFromString("#5ec23a");
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(glow), "bd"));
            hover.Setters.Add(new Setter(UIElement.EffectProperty, new DropShadowEffect { Color = glow, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.9 }, "bd"));
            tpl.Triggers.Add(hover);
            b.Template = tpl;
            return b;
        }
    }
}
