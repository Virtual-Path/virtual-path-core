using System;
using System.Collections.Generic;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class PlcSimulationViewModelTests
{
    private sealed class ManualClock : IPlaybackClock
    {
        private Action<TimeSpan>? _onTick;
        public bool IsRunning { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }

        public void Start(Action<TimeSpan> onTick)
        {
            _onTick = onTick;
            IsRunning = true;
            StartCount++;
        }

        public void Stop()
        {
            IsRunning = false;
            StopCount++;
        }

        public void Tick(TimeSpan elapsed) => _onTick?.Invoke(elapsed);
        public void TickMs(double ms) => Tick(TimeSpan.FromMilliseconds(ms));
    }

    private static PlcPlaybackEngine Engine()
        => new(PlcTestData.ClosedLoopCylinderDocument(), PlcTestData.ClosedLoopCylinderResult());

    [Fact]
    public void Load_RewindsToZeroEmitsFrameAndNotifiesState()
    {
        var clock = new ManualClock();
        using var vm = new PlcSimulationViewModel(clock);
        var frames = new List<PlcPlaybackFrame>();
        int stateChanges = 0;
        vm.FrameChanged += frames.Add;
        vm.StateChanged += () => stateChanges++;

        vm.Load(Engine());

        Assert.True(vm.HasScenario);
        Assert.Equal(1000, vm.DurationMs);
        Assert.Equal(10, vm.ScanCycleMs);
        Assert.Equal(101, vm.ScanCount);
        Assert.Equal(0, vm.TimeMs);
        Assert.False(vm.IsPlaying);
        Assert.Single(frames);
        Assert.Equal(0, frames[0].TimeMs);
        Assert.Equal(1, stateChanges);
        Assert.NotNull(vm.CurrentFrame);
        Assert.False(clock.IsRunning);
    }

    [Fact]
    public void PlayTickSpeedAndAutoPauseAtEnd()
    {
        var clock = new ManualClock();
        using var vm = new PlcSimulationViewModel(clock);
        vm.Load(Engine());

        vm.Play();
        Assert.True(vm.IsPlaying);
        Assert.True(clock.IsRunning);
        Assert.Equal(1, clock.StartCount);

        clock.TickMs(500);
        Assert.Equal(500, vm.TimeMs, 3);
        Assert.Equal(500, vm.CurrentFrame!.TimeMs, 3);

        vm.SetSpeed(2.0);
        Assert.Equal(2.0, vm.Speed);
        clock.TickMs(6);
        Assert.Equal(512, vm.TimeMs, 3);
        Assert.Equal("PASS", vm.CurrentFrame!.Device("cam1")!.State);

        int stateChanges = 0;
        vm.StateChanged += () => stateChanges++;
        clock.TickMs(1000);
        Assert.Equal(1000, vm.TimeMs, 3);
        Assert.True(vm.IsAtEnd);
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        Assert.Equal(1, stateChanges);
        Assert.Equal(1000, vm.CurrentFrame!.TimeMs, 3);
    }

    [Fact]
    public void PlayFromEndRestartsAtZero()
    {
        var clock = new ManualClock();
        using var vm = new PlcSimulationViewModel(clock);
        vm.Load(Engine());
        vm.Seek(1000);
        Assert.True(vm.IsAtEnd);

        vm.Play();
        Assert.Equal(0, vm.TimeMs, 3);
        Assert.True(vm.IsPlaying);
        Assert.Equal(0, vm.CurrentFrame!.TimeMs, 3);
    }

    [Fact]
    public void PauseStopsClockAndIgnoresTicks()
    {
        var clock = new ManualClock();
        using var vm = new PlcSimulationViewModel(clock);
        vm.Load(Engine());
        vm.Play();
        clock.TickMs(120);
        vm.Pause();
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        clock.TickMs(300);
        Assert.Equal(120, vm.TimeMs, 3);
        vm.Pause();
        Assert.Equal(1, clock.StopCount);
    }

    [Fact]
    public void SeekClampsAndStepScanPausesThenAdvancesOneScan()
    {
        var clock = new ManualClock();
        using var vm = new PlcSimulationViewModel(clock);
        vm.Load(Engine());

        var frames = new List<PlcPlaybackFrame>();
        vm.FrameChanged += frames.Add;
        vm.Seek(150);
        Assert.Equal(150, vm.TimeMs);
        Assert.Single(frames);
        Assert.Equal(150, frames[0].TimeMs);

        vm.Seek(-10);
        Assert.Equal(0, vm.TimeMs);
        vm.Seek(5000);
        Assert.Equal(1000, vm.TimeMs);
        Assert.True(vm.IsAtEnd);

        vm.Seek(300);
        vm.Play();
        vm.StepScan();
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        Assert.Equal(310, vm.TimeMs, 3);
        vm.StepScan();
        Assert.Equal(320, vm.TimeMs, 3);
        vm.Restart();
        Assert.Equal(0, vm.TimeMs);
    }

    [Fact]
    public void TogglePlayAndSetSpeedClampingAndClearAndDispose()
    {
        var clock = new ManualClock();
        var vm = new PlcSimulationViewModel(clock);
        vm.Load(Engine());

        vm.TogglePlay();
        Assert.True(vm.IsPlaying);
        vm.TogglePlay();
        Assert.False(vm.IsPlaying);

        vm.SetSpeed(0.001);
        Assert.Equal(0.05, vm.Speed);
        vm.SetSpeed(1000);
        Assert.Equal(64.0, vm.Speed);
        vm.SetSpeed(1.0);
        Assert.Equal(1.0, vm.Speed);

        vm.Play();
        vm.Clear();
        Assert.False(vm.HasScenario);
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        Assert.Null(vm.CurrentFrame);
        Assert.Null(vm.Engine);
        Assert.Equal(0, vm.DurationMs);
        vm.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(vm.CurrentFrame);

        vm.Load(Engine());
        vm.Play();
        vm.Dispose();
        Assert.False(clock.IsRunning);
        Assert.False(vm.IsPlaying);
    }

    [Fact]
    public void LoadWhilePlayingStopsClockAndRewinds()
    {
        var clock = new ManualClock();
        using var vm = new PlcSimulationViewModel(clock);
        vm.Load(Engine());
        vm.Play();
        clock.TickMs(250);
        Assert.Equal(250, vm.TimeMs, 3);

        vm.Load(Engine());
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        Assert.Equal(0, vm.TimeMs);
    }
}
