using static PresentationBench.Gl;
using static System.Math;

namespace PresentationBench;

// Night crossing. The camera flies along a gridded channel between two ridgelines.
internal sealed class Course
{
    private const uint Quads = 7, DepthTest = 0x0B71;
    private static readonly int[] Glyph = [0b101110, 0b010100, 0b110011, 0b001101, 0b100100, 0b011011];
    private double _x, _y;

    internal Course(int width, int height)
    {
        glViewport(0, 0, width, height);
        glMatrixMode(0x1701); // GL_PROJECTION
        glFrustum(-16d / 9, 16d / 9, -1, 1, 1, 96);
        glMatrixMode(0x1700);
    }

    internal bool Hit(double u, double v) => Abs((u - .5) * 19.2 - _x) <= .8 && Abs((.5 - v) * 10.8 - _y) <= .8;

    internal void Draw(double progress, double turns, bool visible, bool flash = false)
    {
        double phase = Tau * progress;
        glClear(0x4100); // color and depth
        glDisable(DepthTest);
        glBegin(Quads);
        glColor3ub(80, 171, 185);
        glVertex3d(-80, -12, -44); glVertex3d(80, -12, -44);
        glColor3ub(11, 15, 56);
        glVertex3d(80, 44, -44); glVertex3d(-80, 44, -44);
        glEnd();
        glBegin(6); // GL_TRIANGLE_FAN
        glColor3ub(236, 248, 219);
        glVertex3d(22, 10, -35);
        for (int i = 0; i <= 72; i++)
            glVertex3d(22 + 4 * Cos(i * Tau / 72), 10 + 4 * Sin(i * Tau / 72), -35);
        glEnd();

        glEnable(DepthTest);
        glBegin(Quads);
        double drift = .55 * Sin(phase), travel = 40 * progress * turns;
        double offset = travel - Floor(travel);
        // Fixed world coordinates for the surface facets as each row passes the camera.
        for (int row = 0; row < 60; row++)
        {
            double z = 2 + row - offset;
            long world = row + (long)Floor(travel);
            for (int i = -20; i < 20; i++)
            {
                int a = (int)((i * 17 + world * 7) & 7);
                bool water = i is >= -3 and < 3;
                if (water) glColor3ub(9, (byte)(46 + a), (byte)(76 + 2 * a));
                else glColor3ub((byte)(29 + 2 * a), (byte)(53 + 7 * a), (byte)(108 + 6 * a));
                glVertex3d(i + drift, Height(i, world), -z);
                glVertex3d(i + drift + 1, Height(i + 1, world), -z);
                glVertex3d(i + drift + 1, Height(i + 1, world + 1), -z - 1);
                glVertex3d(i + drift, Height(i, world + 1), -z - 1);
                if (!water) continue;
                glColor3ub(62, 153, 169);
                Stripe(i + drift, z, 1, .025);
                Stripe(i + drift, z, .025, 1);
            }
            if (world % 5 == 0)
                foreach (int side in new[] { -1, 1 })
                {
                    double x = 2.92 * side + drift;
                    glColor3ub(12, 41, 67);
                    Rect(x - .07, -2.4, .14, 2.05, z);
                    glColor3ub(94, 248, 234);
                    Rect(x - .08, -.58, .16, .45, z);
                }
        }
        glEnd();
        if (!visible) return;

        // A front-facing beacon. At depth 5.4 each world unit spans 100 px at 1080p.
        // Only the sign rim has the reference hue. Never feed its coordinates to WGC.
        _x = .02 * Round(158 * Sin(turns * phase));
        _y = .02 * Round(58 * Sin(2 * turns * phase));
        glDisable(DepthTest);
        glBegin(Quads);
        if (flash) glColor3ub(101, 248, 204);
        else glColor3ub(9, 22, 52);
        Rect(_x - .85, _y - .85, 1.7, 1.7, 5.4);
        glColor3ub(253, 122, 36);
        Rect(_x - .8, _y - .8, 1.6, 1.6, 5.4);
        for (int row = 0; row < 6; row++)
            for (int col = 0; col < 6; col++)
            {
                if ((Glyph[row] & (1 << col)) != 0) glColor3ub(12, 29, 51);
                else glColor3ub(249, 251, 239);
                Rect(_x - .58 + col * .2, _y + .42 - row * .2, .16, .16, 5.4);
            }
        glEnd();
    }

    private static double Height(int column, long row)
    {
        var horizontal = Abs(column) - 3;
        return horizontal <= 0 ? -2.4 : -2.4 + horizontal *
            (.88 + .32 * Sin(column * .6 + row * .34) + .19 * Cos(column * 1.37 - row * .24));
    }

    private static void Stripe(double x, double z, double w, double d)
    {
        glVertex3d(x, -2.394, -z); glVertex3d(x + w, -2.394, -z);
        glVertex3d(x + w, -2.394, -z - d); glVertex3d(x, -2.394, -z - d);
    }

    private static void Rect(double x, double y, double w, double h, double depth)
    {
        glVertex3d(x, y, -depth); glVertex3d(x + w, y, -depth);
        glVertex3d(x + w, y + h, -depth); glVertex3d(x, y + h, -depth);
    }
}
