namespace Fineage.Zone.Geo;

public sealed partial class GeoEngine
{
    /// <summary>
    /// Mobius <c>getValidLocation</c> (GeoEngine.java:431) / <c>canMoveToTarget</c> (:487): walk the geo line with the
    /// axis-major <c>LinePointIterator</c> (one axis per step); each step chains <c>getNearestZ(cur, prevZ)</c> and
    /// refuses the step when the OUTGOING cell fails <c>checkNearestNsweAntiCornerCut(prev, computeNswe(prev, cur))</c>
    /// (the shared <see cref="AntiCornerCut"/>). There is no climb gate: Mobius checks NSWE only (ΔZ merely weights
    /// A*, CellNodeBuffer.java:260). When the grid line reaches the destination XY but the client floor hint snaps to a
    /// different multilayer Z than the walked <c>prevZ</c>, Mobius CT0 <c>GeoEngine.checkMove</c> (:917-927) still accepts
    /// the segment at destination XY with path Z (legacy L2J <c>GeoData.moveCheck</c> rewinds to origin — not Interlude).
    /// Cells without geo are open (NullRegion: NSWE always passes, Z passes through).
    /// <para>
    /// Closed doors are checked first, exactly as Mobius calls <c>checkIfDoorsBetween</c> (:441/:497) before walking
    /// cells, with Mobius's snapped Z values. Fineage has no fence data, so Mobius's <c>checkIfFenceBetween</c>
    /// (:447/:503) has no counterpart here. <paramref name="blocked"/> is true when the destination was not reached.
    /// </para>
    /// </summary>
    public (int X, int Y, int Z) MoveCheck(int ox, int oy, int oz, int tx, int ty, int tz, out bool blocked, DoorTable? doors = null)
    {
        blocked = false;
        int gx = GeoX(ox), gy = GeoY(oy);
        int gtx = GeoX(tx), gty = GeoY(ty);
        int nearestFromZ = NearestZ(gx, gy, oz);
        int nearestToZ = NearestZ(gtx, gty, tz);

        if (doors != null && doors.Blocks(ox, oy, nearestFromZ, tx, ty, nearestToZ))
        {
            blocked = true;
            return (ox, oy, nearestFromZ);
        }

        var it = new LinePointIterator(gx, gy, gtx, gty);
        it.Next(); // first point is guaranteed to be available
        int prevX = it.X, prevY = it.Y, prevZ = nearestFromZ;
        while (it.Next())
        {
            int curX = it.X, curY = it.Y;
            int curZ = NearestZ(curX, curY, prevZ);
            if (HasGeoPos(prevX, prevY) && !AntiCornerCut(prevX, prevY, prevZ, ComputeNswe(prevX, prevY, curX, curY)))
            {
                // Can't move: stay on the previous cell.
                blocked = true;
                return (WorldX(prevX), WorldY(prevY), prevZ);
            }

            prevX = curX;
            prevY = curY;
            prevZ = curZ;
        }

        if (HasGeoPos(prevX, prevY) && prevZ != nearestToZ)
            return (tx, ty, prevZ);

        return (tx, ty, nearestToZ);
    }

    /// <summary>Mobius <c>LinePointIterator</c>: axis-major grid line, one axis per step, no diagonals.</summary>
    struct LinePointIterator
    {
        int _x, _y;
        readonly int _tx, _ty, _dx, _dy, _sx, _sy;
        int _error;
        bool _started;

        public LinePointIterator(int sx, int sy, int tx, int ty)
        {
            _x = sx;
            _y = sy;
            _tx = tx;
            _ty = ty;
            _dx = Math.Abs(tx - sx);
            _dy = Math.Abs(ty - sy);
            _sx = sx < tx ? 1 : -1;
            _sy = sy < ty ? 1 : -1;
            _error = _dx >= _dy ? _dx / 2 : _dy / 2;
            _started = false;
        }

        public readonly int X => _x;
        public readonly int Y => _y;

        public bool Next()
        {
            if (!_started)
            {
                _started = true;
                return true;
            }

            if (_dx >= _dy)
            {
                if (_x == _tx)
                    return false;
                _x += _sx;
                _error += _dy;
                if (_error >= _dx)
                {
                    _y += _sy;
                    _error -= _dx;
                }

                return true;
            }

            if (_y == _ty)
                return false;
            _y += _sy;
            _error += _dx;
            if (_error >= _dy)
            {
                _x += _sx;
                _error -= _dy;
            }

            return true;
        }
    }
}
