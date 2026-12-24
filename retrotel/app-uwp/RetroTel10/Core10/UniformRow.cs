// Lays its children out side by side in equal widths, like a row of bot buttons.
using System;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace RetroTel
{
    public sealed class UniformRow : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            int n = Math.Max(1, Children.Count);
            double each = double.IsInfinity(available.Width) ? double.PositiveInfinity : available.Width / n;
            double height = 0, widest = 0;
            foreach (var c in Children)
            {
                c.Measure(new Size(each, available.Height));
                height = Math.Max(height, c.DesiredSize.Height);
                widest = Math.Max(widest, c.DesiredSize.Width);
            }
            double width = double.IsInfinity(available.Width) ? widest * n : available.Width;
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            int n = Math.Max(1, Children.Count);
            double each = final.Width / n;
            for (int i = 0; i < Children.Count; i++)
                Children[i].Arrange(new Rect(i * each, 0, each, final.Height));
            return final;
        }
    }
}
