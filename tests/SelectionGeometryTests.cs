// Synthetic coordinates only. This program never opens a window or reads desktop pixels.
using System;
using System.Drawing;
using ScreenCollector;

internal static class SelectionGeometryTests
{
    private static int checks;
    private static void Check(bool pass, string assertion)
    {
        if (!pass) throw new Exception(assertion);
        ++checks;
    }
    private static void Main()
    {
        Rectangle all = new Rectangle(-1920, -1080, 4480, 2680);
        Rectangle outer = new Rectangle(-275, -132, 864, 437);
        Point origin = outer.Location;
        Point end = new Point(outer.Right, outer.Bottom);
        Check(SelectionGeometry.Drag(Rectangle.Empty, all, DragPart.Draw, origin, end) == outer, "forward");
        Check(SelectionGeometry.Drag(Rectangle.Empty, all, DragPart.Draw, end, origin) == outer, "reverse");
        Check(SelectionGeometry.Drag(Rectangle.Empty, outer, DragPart.Draw, origin,
            new Point(4000, 4000)) == outer, "clamped draw");
        var inner = new Rectangle(-24, 132, 24, 29);
        var far = new Point(8000, 8000);
        Check(SelectionGeometry.Drag(inner, outer, DragPart.Move, origin, far).Location ==
            new Point(outer.Right - inner.Width, outer.Bottom - inner.Height), "move bottom right");
        Check(SelectionGeometry.Drag(inner, outer, DragPart.Move, far, origin).Location == origin,
            "move top left");
        Check(SelectionGeometry.Drag(inner, outer, DragPart.Left | DragPart.Top, origin, far).Size ==
            new Size(8, 8), "resize minimum");
        Check(SelectionGeometry.Drag(inner, outer, DragPart.Right | DragPart.Bottom, origin, far) ==
            Rectangle.FromLTRB(inner.Left, inner.Top, outer.Right, outer.Bottom), "resize maximum");
        var tiny = new Rectangle(-24, 132, 8, 8);
        Check(SelectionGeometry.Hit(tiny, new Point(-20, 136), 12) == DragPart.Move, "small move");
        Check(SelectionGeometry.Hit(tiny, tiny.Location, 12) == (DragPart.Left | DragPart.Top), "small edge");
        Check(SelectionGeometry.Hit(tiny, new Point(-15, 141), 12) ==
            (DragPart.Right | DragPart.Bottom), "small corner");

        Random generator = new Random(764);
        DragPart[] modes = {DragPart.Move, DragPart.Bottom, DragPart.Left, DragPart.Top, DragPart.Right,
            DragPart.Left | DragPart.Top, DragPart.Right | DragPart.Bottom, DragPart.Left | DragPart.Bottom,
            DragPart.Right | DragPart.Top};
        foreach (var mode in modes)
        for (int test = 0; test < 10000; ++test)
        {
            Point target = new Point(generator.Next(-1500, 1500), generator.Next(-1500, 1500));
            Rectangle changed = SelectionGeometry.Drag(inner, outer, mode, inner.Location, target);
            Check(outer.Contains(changed) && changed.Width >= 8 && changed.Height >= 8, "clipping");
            if (mode == DragPart.Move) Check(changed.Size == inner.Size, "size");
        }
        Console.WriteLine("DEMO Geometry tests passed: " + checks);
    }
}
