using System.Numerics;
using AAEmu.Game.Core.Managers.World;

namespace AAEmu.Game.Physics;

/// <summary>Walks the grid columns crossed by a segment and only the rows it touches in each column.</summary>
internal struct SegmentRegions
{
    private readonly double _startX, _startY, _deltaX, _deltaY;
    private readonly int _endX, _height;
    private int _x, _y, _endY;
    public (int X, int Y) Current => (_x, _y);

    public SegmentRegions(Vector3 from, Vector3 to, int width, int height)
    {
        const double size = WorldManager.REGION_SIZE;
        if (from.X > to.X) (from, to) = (to, from);
        _startX = from.X / size;
        _startY = from.Y / size;
        _deltaX = to.X / size - _startX;
        _deltaY = to.Y / size - _startY;
        _height = height;
        _y = _endY = -1;
        if (!double.IsFinite(_deltaX) || !double.IsFinite(_deltaY) || width <= 0 || height <= 0)
        {
            _x = 0;
            _endX = -1;
            return;
        }
        _x = Cell(_startX, width, 0) - 1;
        _endX = Cell(to.X / size, width - 1, -1);
    }

    private static int Cell(double coordinate, int upper, int lower) =>
        (int)Math.Clamp(Math.Floor(coordinate), lower, upper);

    public bool MoveNext()
    {
        if (++_y <= _endY) return true;
        while (++_x <= _endX)
        {
            var enter = _deltaX == 0 ? 0 : Math.Max(0, (_x - _startX) / _deltaX);
            var leave = _deltaX == 0 ? 1 : Math.Min(1, (_x + 1 - _startX) / _deltaX);
            var firstY = _startY + _deltaY * enter;
            var lastY = _startY + _deltaY * leave;
            _y = Cell(Math.Min(firstY, lastY), _height, 0);
            _endY = Cell(Math.Max(firstY, lastY), _height - 1, -1);
            if (_y <= _endY) return true;
        }
        return false;
    }
}
