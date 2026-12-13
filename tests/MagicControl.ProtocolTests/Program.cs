using System.Buffers.Binary;
using MagicControl.Protocol;

static class Program
{
    static int Main()
    {
        try
        {
            RoundTripCoordinates(0,0); RoundTripCoordinates(100,400);
            RoundTripCoordinates(-800,-1200); RoundTripCoordinates(-1100,-1589);
            RejectTruncatedAndWrongId(); DecodeGeneration1();
            Console.WriteLine("Touch protocol tests passed (6 checks)."); return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void RoundTripCoordinates(int x,int y)
    {
        var r=new byte[22]; r[0]=0x12; r[1]=1;
        BinaryPrimitives.WriteInt16LittleEndian(r.AsSpan(2,2),-7);
        BinaryPrimitives.WriteInt16LittleEndian(r.AsSpan(4,2),12);
        Encode12Bit(x,y,r.AsSpan(14,8)); r[21]=0x40;
        if(!TouchReportParser.TryParse(MagicMouseModel.Generation2,r,123,out var f)) throw new Exception("Valid MM2 report rejected.");
        var p=System.Linq.Enumerable.Single(f!.Touches);
        Equal(x,p.X); Equal(y,p.Y); Equal((short)-7,f.DeltaX); Equal((short)12,f.DeltaY);
        if(!p.IsTouching) throw new Exception("Touch state was not recognised.");
    }
    static void Encode12Bit(int x,int y,Span<byte> t)
    {
        int xx=x&0xFFF, yy=(-y)&0xFFF;
        t[0]=(byte)xx; t[1]=(byte)(((xx>>8)&0x0F)|((yy&0x0F)<<4));
        t[2]=(byte)(yy>>4); t[3]=40; t[4]=30; t[5]=12; t[6]=0; t[7]=0x40;
    }
    static void RejectTruncatedAndWrongId()
    {
        if(TouchReportParser.TryParse(MagicMouseModel.Generation2,new byte[13],0,out _)) throw new Exception("Truncated report accepted.");
        var wrong=new byte[14]; wrong[0]=0x29;
        if(TouchReportParser.TryParse(MagicMouseModel.Generation2,wrong,0,out _)) throw new Exception("Wrong report ID accepted.");
    }
    static void DecodeGeneration1()
    {
        var r=new byte[14]; r[0]=0x29;
        int dx=(-3)&0x3FF,dy=5; r[1]=(byte)dx;r[2]=(byte)dy;r[3]=(byte)(1|(((dx>>8)&3)<<2)|(((dy>>8)&3)<<4));
        r[6]=200;r[7]=0x10;r[8]=0x10;r[13]=0x30;
        if(!TouchReportParser.TryParse(MagicMouseModel.Generation1,r,0,out var f)) throw new Exception("MM1 report rejected.");
        Equal((short)-3,f!.DeltaX);Equal((short)5,f.DeltaY);Equal(200,f.Touches[0].X);Equal(-256,f.Touches[0].Y);
    }
    static void Equal<T>(T expected,T actual){if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new Exception($"Expected {expected}, got {actual}.");}
}
