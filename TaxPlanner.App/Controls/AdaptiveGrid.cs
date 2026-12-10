using System.Windows;
using System.Windows.Controls.Primitives;

namespace TaxPlanner.App.Controls;

public sealed class AdaptiveGrid : UniformGrid
{
    public double MinimumItemWidth { get; set; } = 230;
    public int MaximumColumns { get; set; } = 3;

    protected override Size MeasureOverride(Size constraint)
    {
        var columns = double.IsFinite(constraint.Width) ? (int)(constraint.Width / MinimumItemWidth) : 1;
        Columns = Math.Clamp(columns, 1, MaximumColumns);
        return base.MeasureOverride(constraint);
    }
}
