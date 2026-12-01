namespace Hypapdf;

/// <summary>A rectangle in PDF user space (points; the origin is at the bottom left).</summary>
/// <param name="Left">The smaller x coordinate.</param>
/// <param name="Bottom">The smaller y coordinate.</param>
/// <param name="Right">The larger x coordinate.</param>
/// <param name="Top">The larger y coordinate.</param>
public readonly record struct PdfRectangle(double Left, double Bottom, double Right, double Top)
{
    /// <summary>The US Letter page size, used when a page declares no valid media box.</summary>
    public static readonly PdfRectangle Letter = new(0, 0, 612, 792);

    /// <summary>The width.</summary>
    public double Width => Right - Left;

    /// <summary>The height.</summary>
    public double Height => Top - Bottom;

    internal static PdfRectangle? FromArray(PdfArray? array)
    {
        if (array is null || array.Count < 4)
        {
            return null;
        }

        var x1 = array.GetNumber(0);
        var y1 = array.GetNumber(1);
        var x2 = array.GetNumber(2);
        var y2 = array.GetNumber(3);
        if (!double.IsFinite(x1) || !double.IsFinite(y1) || !double.IsFinite(x2) || !double.IsFinite(y2) || x1 == x2 || y1 == y2)
        {
            return null;
        }

        return new PdfRectangle(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
    }

    internal PdfRectangle Intersect(PdfRectangle other)
    {
        var left = Math.Max(Left, other.Left);
        var bottom = Math.Max(Bottom, other.Bottom);
        var right = Math.Min(Right, other.Right);
        var top = Math.Min(Top, other.Top);
        return right > left && top > bottom ? new PdfRectangle(left, bottom, right, top) : this;
    }
}

internal readonly struct Matrix
{
    public static readonly Matrix Identity = new(1, 0, 0, 1, 0, 0);

    public readonly double A;
    public readonly double B;
    public readonly double C;
    public readonly double D;
    public readonly double E;
    public readonly double F;

    public Matrix(double a, double b, double c, double d, double e, double f)
    {
        A = a;
        B = b;
        C = c;
        D = d;
        E = e;
        F = f;
    }

    public static Matrix FromArray(PdfArray? array)
    {
        if (array is null || array.Count < 6)
        {
            return Identity;
        }

        return new Matrix(array.GetNumber(0, 1), array.GetNumber(1), array.GetNumber(2), array.GetNumber(3, 1), array.GetNumber(4), array.GetNumber(5));
    }

    /// <summary>This matrix applied first, then <paramref name="m"/>.</summary>
    public Matrix Multiply(in Matrix m) => new(
        (A * m.A) + (B * m.C),
        (A * m.B) + (B * m.D),
        (C * m.A) + (D * m.C),
        (C * m.B) + (D * m.D),
        (E * m.A) + (F * m.C) + m.E,
        (E * m.B) + (F * m.D) + m.F);

    public Matrix Translate(double tx, double ty) => new(A, B, C, D, (tx * A) + (ty * C) + E, (tx * B) + (ty * D) + F);

    public (double X, double Y) Transform(double x, double y) => ((x * A) + (y * C) + E, (x * B) + (y * D) + F);
}
