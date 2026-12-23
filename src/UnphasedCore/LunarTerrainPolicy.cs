// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public static class LunarTerrainPolicy
{
    public const int EdgeContrast = 48;
    public static bool Refine(float pixel, float step) => pixel <= step * .5f;
    public static bool AcceptCorrections(int count, int pixels) => count <= Math.Min(4096, pixels / 100);
}
