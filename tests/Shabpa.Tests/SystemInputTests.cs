using System.Runtime.InteropServices;
using Shabpa.Core;

namespace Shabpa.Tests;

public class SystemInputTests
{
    private static readonly MeterRow Input = new(true, 0, 1, 7, -3, 103456, 500, 1000);

    [Fact]
    public void Scales_once_and_expires()
    {
        var result = SystemInput.Select([Input], 400);
        Assert.Equal(103.456, result.Fresh(3400));
        Assert.Null(result.Fresh(3401));
        Assert.Null(result.Fresh(399));
        Assert.Equal(0d, SystemInput.Select([Input with { Raw = 0 }], 400).Fresh(400));
        Assert.Equal(207d, SystemInput.Select([Input with { Raw = 207, Modifier = 0 }], 400).Fresh(400));
        Assert.DoesNotContain("103.46", result.Technical(3401));
    }

    [Theory]
    [InlineData(false,"۱۰۳٫۵ W")]
    [InlineData(true,"103.5 W")]
    public void Sidebar_and_energy_card_share_a_meter_only_display(bool english,string expected)
    {
        using var language = L.Scope(english);
        var reading = SystemInput.Select([Input], 100);
        Assert.Equal(expected, reading.Display(101));
        Assert.Null(reading.Display(3101));
        Assert.Contains("expired",reading.Technical(3101));
        Assert.Null(SystemInput.Empty.Display(100));
    }

    [Fact]
    public void Scope_and_units_must_be_proven()
    {
        Assert.Null(SystemInput.Select([], 100).Watts);
        Assert.Null(SystemInput.Select([Input,Input], 100).Watts);
        Assert.Null(SystemInput.Select([Input,Input with { Raw = -1 }], 100).Watts);
        foreach (var bad in new[] {
            Input with { WholeComputer = false }, Input with { Type = 1 }, Input with { Type = 2 },
            Input with { Capabilities = 257 }, Input with { Capabilities = 0 }, Input with { Units = 10 },
            Input with { RateUnits = 1 }, Input with { PeriodMs = 0 }, Input with { PeriodMs = 3001 }, Input with { AverageMs = 3001 },
            Input with { Modifier = -2 }, Input with { Raw = -1 }, Input with { Raw = uint.MaxValue },
            Input with { Raw = 500000000 } })
            Assert.Null(SystemInput.Select([bad], 100).Watts);
        Assert.Equal(103.456, SystemInput.Select([Input, Input with {Type = 1}],100).Watts);
    }

    [Fact]
    public void Chip_and_cpu_are_never_system_input()
    {
        var pci = new Pci(4,0,0);
        var chip = new EnergyPower(45,EnergySource.Asic,100) { Pci=pci,Origin="ADL[23]" };
        var s = new SensorSnapshot { CpuWatts=22.1, CpuMeasured=true, GpuWatts=45, GpuSource=chip.Source,
            PowerDecision=new PowerChannels(chip,null,"ADL").Decide(3,pci,100) };
        Assert.True(EnergyPower.CpuValid(s,100));
        Assert.Equal(chip,EnergyPower.Live(s,100));
        Assert.Null(EnergyPower.Live(s,3101));
        Assert.False(EnergyPower.HasTotal(s with { TotalWatts=550, RestWatts=250 }));
        Assert.Null(SystemInput.Empty.Fresh(100));
        Assert.Null(PowerIdentity.Select(chip,3,new Pci(3,0,0),100));
        Assert.Null(PowerIdentity.Select(chip,3,null,100));
        var board = chip with { Watts=83, Source=EnergySource.Board, Origin="ADL[73]" };
        Assert.Equal(board,new PowerChannels(chip,board,"test").Decide(3,pci,100).Candidate);
        Assert.Equal(103.456,SystemInput.Select([Input],100).Fresh(100));
    }

    [Fact]
    public void Adl_does_not_reuse_an_omitted_board_slot()
    {
        const int bytes = 4 + 256 * 8;
        IntPtr p = Marshal.AllocHGlobal(bytes);
        try
        {
            for (int offset=0;offset<bytes;offset+=4) Marshal.WriteInt32(p,offset,1);
            AmdGpu.PrepareSensors(p);
            Assert.Equal(bytes,Marshal.ReadInt32(p));
            for (int offset=4;offset<bytes;offset+=4) Assert.Equal(0,Marshal.ReadInt32(p,offset));
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    [Fact]
    public async Task Slow_or_denied_provider_does_not_queue_or_block_ticks()
    {
        int calls=0;
        using var gate = new ManualResetEventSlim();
        var sampler = new InputSampler(at => {
            Interlocked.Increment(ref calls);
            gate.Wait(TimeSpan.FromSeconds(3));
            throw new UnauthorizedAccessException();
        });
        sampler.Tick(false,0);
        Assert.Equal(0,calls);
        sampler.Tick(true,100);
        try
        {
            for (int i=0;i<200 && Volatile.Read(ref calls)==0;i++) await Task.Delay(5);
            for (int i=0;i<200;i++) Assert.Null(sampler.Tick(true,101+i).Watts);
            Assert.Equal(1,calls);
        }
        finally { gate.Set(); }
        for (int i=0;i<200 && sampler.Tick(true,500).Reason!="access denied";i++) await Task.Delay(5);
        Assert.Equal("access denied",sampler.Tick(true,501).Reason);
        Assert.Null(sampler.Tick(true,60000).Watts);
        Assert.Equal(1,calls);
    }
}
