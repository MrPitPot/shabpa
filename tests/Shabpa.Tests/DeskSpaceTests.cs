namespace Shabpa.Tests;

public class DeskSpaceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstOfferAndChoiceSurviveRelaunch(bool accepted)
    {
        var temp = System.IO.Directory.CreateTempSubdirectory("boofi-pref-");
        try
        {
            var store = new Store(temp.FullName);
            store.Load();
            Assert.False(store.State.Settings.DesktopBoofiEnabled);
            Assert.False(store.State.Settings.DesktopBoofiOffered);
            store.State.Settings.DesktopBoofiOffered = true;
            store.State.Settings.DesktopBoofiEnabled = accepted;
            store.Save();
            store.Flush();
            var again = new Store(temp.FullName);
            again.Load();
            Assert.True(again.State.Settings.DesktopBoofiOffered);
            Assert.Equal(accepted,again.State.Settings.DesktopBoofiEnabled);
        }
        finally { temp.Delete(true); }
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public void VisibleFeetTrackMovingSurface(double dpi)
    {
        var rig = DeskFootprint.At(dpi);
        var body = new DeskBody();
        body.Throw(200, 1900);
        PxBox work = new(-1920,-120,1920,1080);
        for (int i=0; i<100; i++)
        {
            PxBox window = new(-1720+i,125+i,1000,600);
            var p = DeskSpace.Perch(window,work,rig.Width,rig.Height,dpi)!.Value;
            body.Land(p);
            var host = rig.Host(new Pt(body.X,body.Y));
            Assert.InRange(Math.Abs(host.y + (DeskFootprint.HostHeight - DeskFootprint.VisualPad - 7 * .75) * dpi - window.Y),0,1);
            Assert.Equal(0,body.VY);
            Assert.True(body.Resting);
            body.Advance(.05, () => throw new InvalidOperationException());
            Assert.Equal(host,rig.Host(new Pt(body.X,body.Y)));
        }
    }

    [Fact]
    public void ThrowTrajectoryIsIndependentOfRenderingRate()
    {
        static (double,double,double,double,double) Run(int hz)
        {
            var b = new DeskBody { X = 100, Y = 330, MaxX = 860, Floor = 740 };
            b.Throw(8000,-3100);
            for (var i = 0; i < hz; i++) b.Advance(1.0/hz, () => { });
            Assert.InRange(b.X,0,b.MaxX);
            Assert.InRange(b.Y,0,b.Floor);
            Assert.InRange(Math.Sqrt(b.VX*b.VX+b.VY*b.VY),0,DeskBody.MaxSpeed - 1);
            return (b.X,b.Y,b.VX,b.VY,b.TakeImpact());
        }
        Assert.Equal(Run(30),Run(60));
        Assert.Equal(Run(60),Run(144));
    }

    [Fact]
    public void ConnectedEdgeAndTaskbar()
    {
        PxBox left = new(-1600,0,1600,900), right = new(0,0,1920,1040);
        PxBox At(int x,int y) => x < 0 ? left : right;
        var body = new DeskBody { X = -110, Y = 330 };
        body.Throw(2300,0);
        for (int i=0;i<20;i++)
        {
            var monitor = At((int)body.X + 54,330);
            DeskSpace.Bounds(body,monitor,108,104,At);
            body.Step(.016);
        }
        Assert.True(body.X > 0);
        body.Y = 915;
        DeskSpace.Bounds(body,right,162,156,At);
        Assert.Equal(0,body.MinX);
        Assert.Equal(884,body.Floor);
        Assert.Equal(new Pt(0,884),DeskSpace.Fit(new Pt(-1300,1010),right,162,156));
    }

    [Fact]
    public void PerchHasRoomAndAvoidsCaption()
    {
        PxBox area = new(0,0,1920,1040);
        Assert.Null(DeskSpace.Perch(new(0,70,900,450),area,108,104,1));
        Assert.Null(DeskSpace.Perch(new(0,200,300,450),area,108,104,1));
        Assert.Equal(new Pt(396,96),DeskSpace.Perch(new(0,200,900,450),area,108,104,1));
        Assert.True(DeskSpace.Covers(new(-5,-5,1930,1090),new(0,0,1920,1080)));
        Assert.False(DeskSpace.Covers(area,new(0,0,1920,1080)));
    }

    [Fact]
    public void PressDragSlowAndFastRelease()
    {
        Assert.False(DeskSpace.Dragged(new(5,5),new(8,7),1));
        Assert.True(DeskSpace.Dragged(new(5,5),new(15,7),1.5));
        Assert.False(DeskSpace.Thrown(230,19,1));
        Assert.True(DeskSpace.Thrown(-900,500,1.5));
        Assert.Equal((0d,0d),DeskBody.Velocity([(0,2,2),(.05,90,90),(.25,90,90),(.33,90,90)]));
    }
}
