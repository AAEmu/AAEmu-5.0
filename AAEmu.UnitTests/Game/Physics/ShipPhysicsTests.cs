using System;
using System.Collections.Generic;
using System.Numerics;

using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Slaves;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.slaves;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Physics;
using AAEmu.Game.Utils;


using Xunit;

namespace AAEmu.UnitTests.Game.Physics;

public class ShipPhysicsTests
{
    // ----------------------------------------------------------------
    // 1. MathUtil.HalfPi
    // ----------------------------------------------------------------

    [Fact]
    public void MathUtil_HalfPi_Equals_PiOverTwo()
    {
        Assert.Equal(MathF.PI / 2f, MathUtil.HalfPi);
    }

    // ----------------------------------------------------------------
    // 3. NumericExtensions ToCellIndex / ToPathsIndex
    // ----------------------------------------------------------------

    [Fact]
    public void ToCellIndex_KnownCoordinates_ReturnsExpectedCell()
    {
        var pos = new Vector3(2048f, 2048f, 0f);
        var (cx, cy) = pos.ToCellIndex();

        Assert.Equal(2, cx);
        Assert.Equal(2, cy);
    }

    [Fact]
    public void ToCellIndex_Origin_ReturnsZeroZero()
    {
        var pos = new Vector3(0f, 0f, 0f);
        var (cx, cy) = pos.ToCellIndex();

        Assert.Equal(0, cx);
        Assert.Equal(0, cy);
    }

    [Fact]
    public void ToCellIndex_NegativeCoordinates_ReturnsNegativeIndices()
    {
        // Math.Floor(-1 / 1024) = -1
        var pos = new Vector3(-1f, -1f, 0f);
        var (cx, cy) = pos.ToCellIndex();

        Assert.Equal(-1, cx);
        Assert.Equal(-1, cy);
    }

    [Fact]
    public void ToCellIndex_JustBelowBoundary_StaysInLowerCell()
    {
        var pos = new Vector3(1023.9f, 1023.9f, 0f);
        var (cx, cy) = pos.ToCellIndex();

        Assert.Equal(0, cx);
        Assert.Equal(0, cy);
    }

    [Fact]
    public void ToCellIndex_ExactBoundary_AdvancesToNextCell()
    {
        var pos = new Vector3(1024f, 1024f, 0f);
        var (cx, cy) = pos.ToCellIndex();

        Assert.Equal(1, cx);
        Assert.Equal(1, cy);
    }

    [Fact]
    public void ToPathsIndex_KnownCoordinates_ReturnsExpectedIndex()
    {
        var pos = new Vector3(2048f, 2048f, 0f);
        var (px, py) = pos.ToPathsIndex();

        Assert.Equal(8, px); // 2048 / 256 = 8
        Assert.Equal(8, py);
    }

    [Fact]
    public void ToPathsIndex_Origin_ReturnsZeroZero()
    {
        var pos = new Vector3(0f, 0f, 0f);
        var (px, py) = pos.ToPathsIndex();

        Assert.Equal(0, px);
        Assert.Equal(0, py);
    }

    [Fact]
    public void ToPathsIndex_NegativeCoordinates_ReturnsNegativeIndices()
    {
        var pos = new Vector3(-1f, -1f, 0f);
        var (px, py) = pos.ToPathsIndex();

        Assert.Equal(-1, px);
        Assert.Equal(-1, py);
    }

    [Theory]
    [InlineData(0f, 0f, 0, 0)]
    [InlineData(255.9f, 255.9f, 0, 0)]
    [InlineData(256f, 256f, 1, 1)]
    [InlineData(512f, 768f, 2, 3)]
    public void ToPathsIndex_VariousPositions_MatchesExpected(float x, float y, int expectedPx, int expectedPy)
    {
        var pos = new Vector3(x, y, 0f);
        var (px, py) = pos.ToPathsIndex();

        Assert.Equal(expectedPx, px);
        Assert.Equal(expectedPy, py);
    }

    [Fact]
    public void Slave_HarpoonRope_DefaultsToDisengaged()
    {
        var slave = new Slave();
        Assert.False(slave.HarpoonRope.IsEngaged);
    }

    // ----------------------------------------------------------------
    // 8. WindModelType enum
    // ----------------------------------------------------------------

    [Fact]
    public void WindModelType_HasOfficialValue()
    {
        Assert.True(Enum.IsDefined(typeof(WorldConfig.WindModelType), WorldConfig.WindModelType.Official));
    }

    [Fact]
    public void WindModelType_HasRealisticValue()
    {
        Assert.True(Enum.IsDefined(typeof(WorldConfig.WindModelType), WorldConfig.WindModelType.Realistic));
    }

    [Fact]
    public void WindModelType_OfficialIsZero()
    {
        Assert.Equal(0, (int)WorldConfig.WindModelType.Official);
    }

    [Fact]
    public void WindModelType_RealisticIsOne()
    {
        Assert.Equal(1, (int)WorldConfig.WindModelType.Realistic);
    }

    // ----------------------------------------------------------------
    // 9. NumericExtensions DegToRad / RadToDeg round-trip
    //    (indirect test of the math formulas used by ComputeVisualMaxBankDeg helpers)
    // ----------------------------------------------------------------

    [Theory]
    [InlineData(0f)]
    [InlineData(45f)]
    [InlineData(90f)]
    [InlineData(180f)]
    [InlineData(360f)]
    public void DegToRad_RadToDeg_RoundTrip_Float(float degrees)
    {
        var radians = degrees.DegToRad();
        var backToDeg = radians.RadToDeg();

        Assert.Equal(degrees, backToDeg, precision: 3);
    }

    [Fact]
    public void DegToRad_90Degrees_EqualsHalfPi()
    {
        var rad = 90f.DegToRad();
        Assert.Equal(MathUtil.HalfPi, rad, precision: 5);
    }

    // ----------------------------------------------------------------
    // 10. ShipHarpoonRopeState
    // ----------------------------------------------------------------

    [Fact]
    public void ShipHarpoonRopeState_Default_IsNotEngaged()
    {
        var state = new ShipHarpoonRopeState();
        Assert.False(state.IsEngaged);
    }

    [Fact]
    public void ShipHarpoonRopeState_SetEngaged_IsEngagedReturnsTrue()
    {
        var state = new ShipHarpoonRopeState { IsEngaged = true };
        Assert.True(state.IsEngaged);
    }

    [Fact]
    public void ShipHarpoonRopeState_Default_HasZeroRopeLength()
    {
        var state = new ShipHarpoonRopeState();
        Assert.Equal(0f, state.RopeLength);
    }

    [Fact]
    public void ShipHarpoonRopeState_Default_HookWorldIsZero()
    {
        var state = new ShipHarpoonRopeState();
        Assert.Equal(Vector3.Zero, state.HookWorld);
    }

    [Fact]
    public void ShipHarpoonRopeState_Default_ControllerExpireIsNull()
    {
        var state = new ShipHarpoonRopeState();
        Assert.Null(state.ControllerExpireAtUtc);
    }

    [Fact]
    public void ShipHarpoonRopeState_Clear_ResetsAllFields()
    {
        var state = new ShipHarpoonRopeState
        {
            IsEngaged = true,
            HookWorld = new Vector3(100f, 200f, 300f),
            HookBasisObjId = 42,
            HookLocalInBasis = new Vector3(1f, 2f, 3f),
            RopeLength = 50f,
            LastTeared = true,
            LastCutout = true,
            MaxLaunchRange = 100f,
            HookAttachedToTerrain = true,
            ControllerExpireAtUtc = DateTime.UtcNow
        };

        state.Clear();

        Assert.False(state.IsEngaged);
        Assert.Equal(Vector3.Zero, state.HookWorld);
        Assert.Equal(0u, state.HookBasisObjId);
        Assert.Equal(Vector3.Zero, state.HookLocalInBasis);
        Assert.Equal(0f, state.RopeLength);
        Assert.False(state.LastTeared);
        Assert.False(state.LastCutout);
        Assert.Equal(0f, state.MaxLaunchRange);
        Assert.False(state.HookAttachedToTerrain);
        Assert.Null(state.ControllerExpireAtUtc);
    }

    // ----------------------------------------------------------------
    // ShipStaticBarrier.TryCreate validation
    // ----------------------------------------------------------------

    [Fact]
    public void ShipStaticBarrier_TryCreate_NullEntry_ReturnsFalse()
    {
        Assert.False(ShipStaticBarrier.TryCreate(null, out _, out var error));
        Assert.Contains("null", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ShipStaticBarrier_TryCreate_TooFewPoints_ReturnsFalse()
    {
        var dto = new ShipStaticBarrierEntryDto
        {
            Name = "bad",
            PointsXY = new List<List<double>> { new() { 1.0, 2.0 } }
        };

        Assert.False(ShipStaticBarrier.TryCreate(dto, out _, out var error));
        Assert.Contains("at least 2", error);
    }

    [Fact]
    public void ShipStaticBarrier_TryCreate_ZMaxLessThanZMin_ReturnsFalse()
    {
        var dto = new ShipStaticBarrierEntryDto
        {
            Name = "inverted",
            ZMin = 100f,
            ZMax = 50f,
            PointsXY = new List<List<double>>
            {
                new() { 0.0, 0.0 },
                new() { 10.0, 10.0 }
            }
        };

        Assert.False(ShipStaticBarrier.TryCreate(dto, out _, out var error));
        Assert.Contains("ZMax", error);
    }

    [Fact]
    public void ShipStaticBarrier_TryCreate_ValidEntry_ReturnsTrue()
    {
        var dto = new ShipStaticBarrierEntryDto
        {
            Name = "ok_wall",
            ZoneKey = 5,
            ZMin = 0f,
            ZMax = 100f,
            HalfThicknessMeters = 3f,
            Enabled = true,
            PointsXY = new List<List<double>>
            {
                new() { 100.0, 200.0 },
                new() { 300.0, 400.0 }
            }
        };

        Assert.True(ShipStaticBarrier.TryCreate(dto, out var barrier, out _));
        Assert.NotNull(barrier);
        Assert.Equal("ok_wall", barrier.Name);
        Assert.Equal(5u, barrier.ZoneKey);
        Assert.Equal(3f, barrier.HalfThicknessMeters);
    }
}
