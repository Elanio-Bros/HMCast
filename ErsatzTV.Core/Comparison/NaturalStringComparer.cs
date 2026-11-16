#nullable enable

using System;
using System.Collections.Generic;

namespace ErsatzTV.Core.Comparison;

public class NaturalStringComparer : IComparer<string?>
{
    public static readonly NaturalStringComparer OrdinalIgnoreCase = new(true);
    public static readonly NaturalStringComparer Ordinal = new(false);

    private readonly bool _ignoreCase;

    public NaturalStringComparer(bool ignoreCase = true)
    {
        _ignoreCase = ignoreCase;
    }

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int ix = 0, iy = 0;
        int lenX = x.Length, lenY = y.Length;

        while (ix < lenX && iy < lenY)
        {
            char cx = x[ix];
            char cy = y[iy];

            if (char.IsDigit(cx) && char.IsDigit(cy))
            {
                int startX = ix;
                while (ix < lenX && char.IsDigit(x[ix])) ix++;

                int startY = iy;
                while (iy < lenY && char.IsDigit(y[iy])) iy++;

                // Ignora zeros à esquerda para comparar magnitude numérica
                int nonZeroX = startX;
                while (nonZeroX < ix && x[nonZeroX] == '0') nonZeroX++;

                int nonZeroY = startY;
                while (nonZeroY < iy && y[nonZeroY] == '0') nonZeroY++;

                int numLenX = ix - nonZeroX;
                int numLenY = iy - nonZeroY;

                if (numLenX != numLenY)
                {
                    return numLenX.CompareTo(numLenY);
                }

                while (nonZeroX < ix && nonZeroY < iy)
                {
                    if (x[nonZeroX] != y[nonZeroY])
                    {
                        return x[nonZeroX].CompareTo(y[nonZeroY]);
                    }
                    nonZeroX++;
                    nonZeroY++;
                }

                // Desempate por quantidade de zeros à esquerda (ex: "02" vs "2")
                int totalLenX = ix - startX;
                int totalLenY = iy - startY;
                if (totalLenX != totalLenY)
                {
                    return totalLenX.CompareTo(totalLenY);
                }
            }
            else
            {
                int cmp;
                if (_ignoreCase)
                {
                    cmp = char.ToUpperInvariant(cx).CompareTo(char.ToUpperInvariant(cy));
                }
                else
                {
                    cmp = cx.CompareTo(cy);
                }

                if (cmp != 0)
                {
                    return cmp;
                }

                ix++;
                iy++;
            }
        }

        return lenX.CompareTo(lenY);
    }
}
