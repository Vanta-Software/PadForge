using PadForge.Core.Model;

namespace PadForge.Core.Tests;

public class WheelTests
{
    [Fact]
    public void Steering_covers_the_stick_over_the_chosen_angle()
    {
        var wheel = new WheelSettings { Degrees = 450, AntiDeadzone = 0 };
        Assert.Equal(0, wheel.Steer(new short[] { 0 }));
        Assert.Equal(32767, wheel.Steer(new short[] { short.MaxValue }));
        Assert.Equal(-32767, wheel.Steer(new short[] { short.MinValue }));
        Assert.InRange(wheel.Steer(new short[] { 8192 }), 16300, 16500); // a quarter of 900° is half of 450°
        Assert.True((wheel with { SteerInverted = true }).Steer(new short[] { 8192 }) < 0);
        Assert.True((wheel with { AntiDeadzone = 0.2 }).Steer(new short[] { 200 }) > 6000);
    }

    [Fact]
    public void Pedals_go_from_released_to_fully_pressed_in_both_directions()
    {
        var pedal = new PedalAxis(1);
        Assert.Equal(0, WheelSettings.Pedal(new short[] { 0, short.MaxValue }, pedal));
        Assert.Equal(0, WheelSettings.Pedal(new short[] { 0, 31500 }, pedal)); // slack
        Assert.Equal(255, WheelSettings.Pedal(new short[] { 0, short.MinValue }, pedal));
        Assert.Equal(255, WheelSettings.Pedal(new short[] { 0, 32767 }, new PedalAxis(1, -32768, 32767)));
        Assert.Equal(0, WheelSettings.Pedal(new short[] { 0 }, pedal)); // axis the wheel does not have
    }

    [Fact]
    public void Calibration_picks_the_axis_that_moved()
    {
        var rest = new short[] { 0, 32767, 32767 };
        Assert.Equal(2, WheelSettings.MovedAxis(rest, new short[] { 900, 32767, -32768 }));
        Assert.Equal(-1, WheelSettings.MovedAxis(rest, new short[] { 900, 30000, 32767 }));
    }
}
