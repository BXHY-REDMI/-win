using System.Buffers.Binary;
using MagicControl.Protocol;
using MagicControl.Models;
using MagicControl.Services;

static class Program
{
    static int Main()
    {
        try
        {
            RoundTripCoordinates(0,0); RoundTripCoordinates(100,400);
            RoundTripCoordinates(-800,-1200); RoundTripCoordinates(-1100,-1589);
            RejectTruncatedAndWrongId(); DecodeGeneration1(); A1657EightByteMotionReportIsAccepted();
            A1657ContactStatesFollowProtocol(); ParserEnforcesMaximumContactCount();
            SwipeIsRecognisedOnce(); TwoFingerScrollUsesAccumulatedDelta();
            TapGesturesRequireQuickStationaryUnpressedContacts();
            StaleFramesAreIgnoredWithoutRewindingGestureState();
            PinchIsRecognised(); NoiseIsIgnored(); ContactChangeResetsGesture();
            A1657ProcessorDecodesAndRecognisesSwipe(); OtherDevicesAreRejected();
            GestureActionsAreOptInByDefault(); PinchBaselineSurvivesScroll(); GestureOptionsRejectNonFinite(); GestureActionMappingIsDeterministic();
            DriverArchiveRejectsTraversalAndDuplicatePaths(); DriverArchiveExtractsValidPackage();
            MagicMouseFilterPacketIsValidated(); FilterCaptureRequiresUniqueSelectedA1657(); A1657ModeReportIsStrictlyTargeted();
            MagicKeyboardMapPacketIsValidated();
            BluetoothReconnectRequiresOneExactCollection();
            Console.WriteLine("Touch protocol, gesture, A1657 pipeline, and safety-default tests passed."); return 0;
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
    static void A1657EightByteMotionReportIsAccepted()
    {
        var report = new byte[8];
        report[0] = 0x12;
        report[1] = 0x03;
        BinaryPrimitives.WriteInt16LittleEndian(report.AsSpan(2, 2), -17);
        BinaryPrimitives.WriteInt16LittleEndian(report.AsSpan(4, 2), 29);

        if (!TouchReportParser.TryParse(MagicMouseModel.Generation2, report, 456, out var frame))
            throw new Exception("The documented 8-byte A1657 motion-only report was rejected.");

        Equal((short)-17, frame!.DeltaX);
        Equal((short)29, frame.DeltaY);
        Equal(MouseButtons.Left | MouseButtons.Right, frame.Buttons);
        Equal(0, frame.Touches.Count);

        for (var length = 9; length < 14; length++)
        {
            if (TouchReportParser.TryParse(
                    MagicMouseModel.Generation2, report.AsSpan(0, 8).ToArray().Concat(new byte[length - 8]).ToArray(),
                    0, out _))
                throw new Exception($"Invalid {length}-byte A1657 report was accepted.");
        }

        var emptyTouchHeader = new byte[14];
        emptyTouchHeader[0] = 0x12;
        if (!TouchReportParser.TryParse(MagicMouseModel.Generation2, emptyTouchHeader, 0, out var emptyFrame) ||
            emptyFrame!.Touches.Count != 0)
            throw new Exception("The documented 14-byte zero-contact A1657 report was rejected.");
    }

    static void A1657ContactStatesFollowProtocol()
    {
        var report = ReportWithContact(120);
        report[21] = 0x20; // Documented non-zero near-field state.
        if (!TouchReportParser.TryParse(MagicMouseModel.Generation2, report, 789, out var frame))
            throw new Exception("A1657 near-field contact report was rejected.");
        if (!frame!.Touches.Single().IsTouching)
            throw new Exception("A non-zero A1657 contact-state nibble was incorrectly treated as no contact.");

        report[21] = 0x00;
        if (!TouchReportParser.TryParse(MagicMouseModel.Generation2, report, 790, out frame))
            throw new Exception("A1657 zero-state contact report was rejected.");
        if (frame!.Touches.Single().IsTouching)
            throw new Exception("A zero A1657 contact-state nibble was incorrectly treated as an active contact.");
    }

    static void ParserEnforcesMaximumContactCount()
    {
        var mm2Fifteen = new byte[14 + 15 * 8];
        mm2Fifteen[0] = 0x12;
        if (!TouchReportParser.TryParse(MagicMouseModel.Generation2, mm2Fifteen, 0, out _))
            throw new Exception("The documented maximum of 15 A1657 touch records was rejected.");

        var mm2Sixteen = new byte[14 + 16 * 8];
        mm2Sixteen[0] = 0x12;
        if (TouchReportParser.TryParse(MagicMouseModel.Generation2, mm2Sixteen, 0, out _))
            throw new Exception("An A1657 report exceeding 15 touch records was accepted.");

        var mm1Sixteen = new byte[6 + 16 * 8];
        mm1Sixteen[0] = 0x29;
        if (TouchReportParser.TryParse(MagicMouseModel.Generation1, mm1Sixteen, 0, out _))
            throw new Exception("A generation-1 Magic Mouse report exceeding 15 touch records was accepted.");
    }

    static void DecodeGeneration1()
    {
        var r=new byte[14]; r[0]=0x29;
        int dx=(-3)&0x3FF,dy=5; r[1]=(byte)dx;r[2]=(byte)dy;r[3]=(byte)(1|(((dx>>8)&3)<<2)|(((dy>>8)&3)<<4));
        r[6]=200;r[7]=0x00;r[8]=0x10;r[13]=0x30;
        if(!TouchReportParser.TryParse(MagicMouseModel.Generation1,r,0,out var f)) throw new Exception("MM1 report rejected.");
        Equal((short)-3,f!.DeltaX);Equal((short)5,f.DeltaY);Equal(200,f.Touches[0].X);Equal(-256,f.Touches[0].Y);
    }
    static void SwipeIsRecognisedOnce()
    {
        var e=new GestureEngine(); e.Process(Frame(P(1,0,0)));
        var g=e.Process(Frame(P(1,120,5)));
        Equal(GestureKind.SwipeRight,g!.Kind);
        if(e.Process(Frame(P(1,180,5))) is not null) throw new Exception("Swipe repeated before touch release.");
        e.Process(Frame()); e.Process(Frame(P(1,-100,0))); Equal(GestureKind.SwipeLeft,e.Process(Frame(P(1,-220,0)))?.Kind);
    }
    static void TwoFingerScrollUsesAccumulatedDelta()
    {
        var e=new GestureEngine(); e.Process(Frame(P(1,0,0),P(2,100,0)));
        var g=e.Process(Frame(P(1,0,30),P(2,100,30)));
        Equal(GestureKind.TwoFingerScroll,g!.Kind); Equal(30.0,g.DeltaY);
    }
    static void TapGesturesRequireQuickStationaryUnpressedContacts()
    {
        var single = new GestureEngine();
        single.Process(FrameAt(100, P(1, 50, 50)));
        if (single.Process(new TouchFrame(MagicMouseModel.Generation2, MouseButtons.None, 0, 0,
                Array.Empty<TouchPoint>(), 500_000, HasTouchData: false)) is not null)
            throw new Exception("An A1657 motion-only packet was misclassified as a touch release.");
        Equal(GestureKind.SingleFingerTap, single.Process(FrameAt(1_000_100))?.Kind);

        var two = new GestureEngine();
        two.Process(FrameAt(2_000_000, P(1, 0, 0), P(2, 100, 0)));
        Equal(GestureKind.TwoFingerTap, two.Process(FrameAt(3_000_000))?.Kind);

        var three = new GestureEngine();
        three.Process(FrameAt(4_000_000, P(1, 0, 0), P(2, 50, 0), P(3, 100, 0)));
        Equal(GestureKind.ThreeFingerTap, three.Process(FrameAt(5_000_000))?.Kind);

        var held = new GestureEngine();
        held.Process(FrameAt(100, P(1, 0, 0)));
        if (held.Process(FrameAt(3_000_101)) is not null)
            throw new Exception("A long press was misclassified as a tap.");

        var moved = new GestureEngine();
        moved.Process(FrameAt(100, P(1, 0, 0)));
        moved.Process(FrameAt(200, P(1, 40, 0)));
        if (moved.Process(FrameAt(300)) is not null)
            throw new Exception("A moved contact was misclassified as a tap.");

        var clicked = new GestureEngine();
        clicked.Process(new TouchFrame(MagicMouseModel.Generation2, MouseButtons.Left, 0, 0,
            new[] { P(1, 0, 0) }, 100));
        if (clicked.Process(new TouchFrame(MagicMouseModel.Generation2, MouseButtons.None, 0, 0,
                Array.Empty<TouchPoint>(), 200)) is not null)
            throw new Exception("A physical mouse click also generated a touch tap.");

        var clickWithMotionReport = new GestureEngine();
        clickWithMotionReport.Process(FrameAt(100, P(1, 0, 0)));
        clickWithMotionReport.Process(new TouchFrame(MagicMouseModel.Generation2, MouseButtons.Left, 0, 0,
            Array.Empty<TouchPoint>(), 150, HasTouchData: false));
        if (clickWithMotionReport.Process(FrameAt(200)) is not null)
            throw new Exception("A physical click in an A1657 motion-only report also generated a touch tap.");
    }
    static void StaleFramesAreIgnoredWithoutRewindingGestureState()
    {
        var e = new GestureEngine(new GestureEngineOptions(25, 18, 24));
        e.Process(FrameAt(100, P(1, 0, 0)));
        if (e.Process(FrameAt(300, P(1, 10, 0))) is not null)
            throw new Exception("Sub-threshold movement emitted a gesture before a stale frame.");
        if (e.Process(FrameAt(200, P(1, 1000, 0))) is not null)
            throw new Exception("An out-of-order HID frame emitted a gesture.");
        if (e.Process(FrameAt(400, P(1, 20, 0))) is not null)
            throw new Exception("An out-of-order HID frame rewound the active gesture baseline.");
        Equal(GestureKind.SwipeRight, e.Process(FrameAt(500, P(1, 30, 0)))?.Kind);

        var released = new GestureEngine(new GestureEngineOptions(25, 18, 24));
        released.Process(FrameAt(1000, P(1, 0, 0)));
        released.Process(FrameAt(1200));
        if (released.Process(FrameAt(1100, P(1, 1000, 0))) is not null ||
            released.Process(FrameAt(1300, P(1, 1010, 0))) is not null ||
            released.Process(FrameAt(1400, P(1, 1030, 0))) is not null)
            throw new Exception("A stale frame after contact release established a new gesture baseline.");
    }
    static void PinchIsRecognised()
    {
        var e=new GestureEngine(); e.Process(Frame(P(1,0,0),P(2,100,0)));
        var g=e.Process(Frame(P(1,20,0),P(2,80,0)));
        Equal(GestureKind.PinchIn,g!.Kind);
        if(g.ScaleDelta >= 0) throw new Exception("Pinch-in scale delta must be negative.");
    }
    static void NoiseIsIgnored()
    {
        var e=new GestureEngine(); e.Process(Frame(P(1,0,0)));
        if(e.Process(Frame(P(1,12,8))) is not null) throw new Exception("Sub-threshold movement emitted a gesture.");
    }
    static void ContactChangeResetsGesture()
    {
        var e=new GestureEngine(); e.Process(Frame(P(1,0,0)));
        e.Process(Frame(P(2,200,0))); // A replacement contact establishes a new baseline.
        if(e.Process(Frame(P(2,230,0))) is not null) throw new Exception("Old contact movement leaked into the new gesture.");
        if(e.Process(Frame(P(2,320,0)))?.Kind != GestureKind.SwipeRight) throw new Exception("New contact did not produce its own swipe.");
    }
    static void A1657ProcessorDecodesAndRecognisesSwipe()
    {
        var device = new HidDeviceInfo("Magic Mouse 2", "Apple", 0x004C, 0x0269,
            @"\\?\hid#test", 0x01, 0x02, 22, 0, 0);
        var processor = new MagicMouseTouchProcessor(device);
        if (!processor.TryProcess(ReportWithContact(0), 100, out var first, out var firstGesture))
            throw new Exception("A1657 touch report was not decoded.");
        if (first!.Touches.Count != 1 || firstGesture is not null)
            throw new Exception("Unexpected first-frame pipeline output.");
        if (!processor.TryProcess(ReportWithContact(140), 200, out _, out var gesture))
            throw new Exception("Second A1657 touch report was not decoded.");
        Equal(GestureKind.SwipeRight, gesture!.Kind);
    }
    static void OtherDevicesAreRejected()
    {
        var keyboard = new HidDeviceInfo("Magic Keyboard", "Apple", 0x004C, 0x0267,
            @"\\?\hid#keyboard", 0x01, 0x06, 8, 0, 0);
        if (MagicMouseTouchProcessor.IsSupportedDevice(keyboard))
            throw new Exception("Keyboard collection was incorrectly accepted as a mouse touch source.");
        var wrongMouse = keyboard with { ProductId = 0x0267, Usage = 0x02 };
        if (MagicMouseTouchProcessor.IsSupportedDevice(wrongMouse))
            throw new Exception("Unrelated Apple device was incorrectly accepted as A1657.");
    }
    static void PinchBaselineSurvivesScroll()
    {
        var e = new GestureEngine();
        e.Process(Frame(P(1,0,0), P(2,100,0)));
        Equal(GestureKind.TwoFingerScroll, e.Process(Frame(P(1,0,20), P(2,100,20)))?.Kind);
        Equal(GestureKind.TwoFingerScroll, e.Process(Frame(P(1,0,40), P(2,100,40)))?.Kind);
        var pinch = e.Process(Frame(P(1,-15,60), P(2,115,60)));
        Equal(GestureKind.PinchOut, pinch?.Kind);
        if (pinch!.ScaleDelta <= 0) throw new Exception("Pinch-out scale delta must be positive after accumulated movement.");
    }
    static void GestureOptionsRejectNonFinite()
    {
        try
        {
            _ = new GestureEngine(new GestureEngineOptions(double.NaN, 18, 24));
            throw new Exception("NaN gesture threshold was accepted.");
        }
        catch (ArgumentOutOfRangeException) { }
    }
    static void GestureActionMappingIsDeterministic()
    {
        var left = GestureActionMapper.Map(new GestureEvent(GestureKind.SwipeLeft, -100, 0, 0, 1));
        Equal(GestureActionCommandKind.KeyboardChord, left[0].Kind);
        if (!left[0].Keys!.SequenceEqual(new ushort[] { 0x5B, 0x11, 0x25 }))
            throw new Exception("Swipe-left mapping does not switch to the previous virtual desktop.");

        var right = GestureActionMapper.Map(new GestureEvent(GestureKind.SwipeRight, 100, 0, 0, 1));
        if (!right[0].Keys!.SequenceEqual(new ushort[] { 0x5B, 0x11, 0x27 }))
            throw new Exception("Swipe-right mapping does not switch to the next virtual desktop.");

        var up = GestureActionMapper.Map(new GestureEvent(GestureKind.SwipeUp, 0, -100, 0, 1));
        if (!up[0].Keys!.SequenceEqual(new ushort[] { 0x5B, 0x09 }))
            throw new Exception("Swipe-up mapping does not open Task View.");
        var down = GestureActionMapper.Map(new GestureEvent(GestureKind.SwipeDown, 0, 100, 0, 1));
        if (!down[0].Keys!.SequenceEqual(new ushort[] { 0x5B, 0x44 }))
            throw new Exception("Swipe-down mapping does not show the desktop.");

        var scroll = GestureActionMapper.Map(new GestureEvent(GestureKind.TwoFingerScroll, 30, 40, 0, 1));
        Equal(2, scroll.Count);
        Equal(GestureActionCommandKind.VerticalWheel, scroll[0].Kind);
        Equal((short)-80, scroll[0].Delta);
        Equal(GestureActionCommandKind.HorizontalWheel, scroll[1].Kind);
        Equal((short)60, scroll[1].Delta);

        var zoomIn = GestureActionMapper.Map(new GestureEvent(GestureKind.PinchOut, 0, 0, 0.3, 1));
        Equal(GestureActionCommandKind.CtrlWheelZoom, zoomIn[0].Kind);
        Equal((short)120, zoomIn[0].Delta);
        var zoomOut = GestureActionMapper.Map(new GestureEvent(GestureKind.PinchIn, 0, 0, -0.3, 1));
        Equal((short)-120, zoomOut[0].Delta);
        try
        {
            _ = GestureActionMapper.Map(new GestureEvent(GestureKind.PinchOut, 0, 0, double.NaN, 1));
            throw new Exception("Non-finite pinch scale was accepted by the action mapper.");
        }
        catch (ArgumentOutOfRangeException) { }
    }


    static void MagicMouseFilterPacketIsValidated()
    {
        var packet = new byte[8 + 4];
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0, 4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4, 4), 17);
        packet[8] = 0x12;
        packet[9] = 0x01;
        packet[10] = 0x02;
        packet[11] = 0x03;

        if (!MagicMouseFilterClient.TryParsePacket(packet, (uint)packet.Length, out var report))
            throw new Exception("A valid A1657 filter packet was rejected.");
        Equal(17u, report!.Sequence);
        if (report.ReportId != 0x12 || !report.Data.SequenceEqual(new byte[] { 0x12, 0x01, 0x02, 0x03 }))
            throw new Exception("The captured HID report bytes were not preserved.");

        if (MagicMouseFilterClient.TryParsePacket(packet, 10, out _))
            throw new Exception("A truncated filter packet was accepted.");

        var wrongId = packet.ToArray();
        wrongId[8] = 0x29;
        if (MagicMouseFilterClient.TryParsePacket(wrongId, (uint)wrongId.Length, out _))
            throw new Exception("An unsupported HID report ID was accepted.");

        var oversized = packet.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(oversized.AsSpan(0, 4), 257);
        if (MagicMouseFilterClient.TryParsePacket(oversized, (uint)oversized.Length, out _))
            throw new Exception("An oversized HID report was accepted.");

        var statusPacket = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(statusPacket.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(statusPacket.AsSpan(4, 4), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(statusPacket.AsSpan(8, 4), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(statusPacket.AsSpan(12, 4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(statusPacket.AsSpan(16, 4), 99);
        if (!MagicMouseFilterClient.TryParseStatusPacket(statusPacket, 20, out var status) ||
            status is not { Version: 1, QueueCapacity: 32, QueuedReports: 7, DroppedReports: 2, NextSequence: 99 })
            throw new Exception("A valid filter status packet was rejected or parsed incorrectly.");

        if (MagicMouseFilterClient.TryParseStatusPacket(statusPacket, 19, out _) ||
            MagicMouseFilterClient.TryParseStatusPacket(statusPacket, 21, out _))
            throw new Exception("A filter status packet with a non-exact length was accepted.");

        var unknownVersion = statusPacket.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(unknownVersion.AsSpan(0, 4), 2);
        if (MagicMouseFilterClient.TryParseStatusPacket(unknownVersion, 20, out _))
            throw new Exception("An unknown filter status protocol version was accepted.");

        var invalidCount = statusPacket.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(invalidCount.AsSpan(8, 4), 33);
        if (MagicMouseFilterClient.TryParseStatusPacket(invalidCount, 20, out _))
            throw new Exception("A filter status queue count beyond capacity was accepted.");
    }

    static void FilterCaptureRequiresUniqueSelectedA1657()
    {
        var selected = new HidDeviceInfo(
            "Magic Mouse 2", "Apple", 0x004C, 0x0269,
            @"\\\\?\\hid#A1657-selected", 0x01, 0x02, 22, 0, 0);
        selected = selected with
        {
            DeviceInstanceId = @"BTHENUM\\A1657_PARENT",
            ParentDeviceInstanceIds = new[] { @"BTHENUM\\A1657_PARENT", @"ROOT\\BT" }
        };
        if (!MagicMouseFilterClient.IsUniqueSelectedDevice(selected, new[] { selected }))
            throw new Exception("A single selected A1657 mouse collection was not accepted for filter capture.");
        if (!MagicMouseFilterClient.IsFilterDevnodeAssociated(selected, @"bthenum\\a1657_parent"))
            throw new Exception("The filter's exact parent devnode was not associated with the selected HID collection.");
        if (MagicMouseFilterClient.IsFilterDevnodeAssociated(selected, @"BTHENUM\\OTHER"))
            throw new Exception("An unrelated filter devnode was associated with the selected HID collection.");
        if (MagicMouseFilterClient.IsFilterDevnodeAssociated(selected with { DeviceInstanceId = @"HID\COLLECTION", ParentDeviceInstanceIds = Array.Empty<string>() }, @"BTHENUM\\A1657_PARENT"))
            throw new Exception("A filter devnode was associated without an ancestor chain.");

        var stalePnpIdentity = selected with { DeviceInstanceId = @"BTHENUM\\A1657_REPLACED" };
        if (MagicMouseFilterClient.IsUniqueSelectedDevice(selected, new[] { stalePnpIdentity }))
            throw new Exception("Filter capture was allowed after the selected HID path was rebound to a different PnP devnode.");

        var other = selected with { DevicePath = @"\\\\?\\hid#A1657-other" };
        if (MagicMouseFilterClient.IsUniqueSelectedDevice(selected, new[] { selected, other }))
            throw new Exception("Filter capture was allowed with multiple A1657 mouse collections.");

        var keyboard = selected with { ProductId = 0x0267, Usage = 0x06 };
        if (MagicMouseFilterClient.IsUniqueSelectedDevice(keyboard, new[] { keyboard }))
            throw new Exception("Filter capture was allowed for a keyboard collection.");
    }

    static void A1657ModeReportIsStrictlyTargeted()
    {
        var a1657Collection = new HidDeviceInfo(
            "Magic Mouse 2", "Apple", 0x004C, 0x0269,
            @"\\?\hid#A1657-vendor", 0xFF00, 0x0001, 3, 0, 3);

        if (!MagicMouseModeService.TryBuildA1657MultitouchEnableReport(
                a1657Collection, out var report))
            throw new Exception("The exact A1657 Bluetooth HID collection was not accepted.");

        if (!report.SequenceEqual(new byte[] { 0xF1, 0x02, 0x01 }))
            throw new Exception("The A1657 feature report bytes do not match the documented mode-switch request.");

        var keyboard = a1657Collection with { ProductId = 0x0267 };
        if (MagicMouseModeService.TryBuildA1657MultitouchEnableReport(keyboard, out _))
            throw new Exception("The A1657 feature report was incorrectly allowed for A1644.");

        var usbMouse = a1657Collection with { VendorId = 0x05AC };
        if (MagicMouseModeService.TryBuildA1657MultitouchEnableReport(usbMouse, out _))
            throw new Exception("The Bluetooth-only A1657 command was allowed for a USB Apple device.");

        var mouseCollection = a1657Collection with { UsagePage = 0x01, Usage = 0x02 };
        if (!MagicMouseModeService.TryBuildA1657MultitouchEnableReport(mouseCollection, out _))
            throw new Exception("The A1657 command was incorrectly restricted to one unverified top-level usage page.");

        var wrongLength = a1657Collection with { FeatureReportLength = 4 };
        if (MagicMouseModeService.TryBuildA1657MultitouchEnableReport(wrongLength, out _))
            throw new Exception("The A1657 feature report was allowed on a mismatched report length.");
    }

    static void BluetoothReconnectRequiresOneExactCollection()
    {
        var original = new HidDeviceInfo("Magic Mouse 2", "Apple", 0x004C, 0x0269,
            @"\\?\hid#old-path", 0x01, 0x02, 22, 0, 0)
        {
            DeviceInstanceId = @"BTHENUM\SYNTHETIC_TEST_DEVICE"
        };
        var reconnected = original with { DevicePath = @"\\?\hid#new-path" };

        if (!ReferenceEquals(reconnected, HidDeviceRecoveryMatcher.FindUniqueMatch(original, new[] { reconnected })))
            throw new Exception("A unique reconnect with the same PnP and HID collection identity was not matched.");
        if (HidDeviceRecoveryMatcher.FindUniqueMatch(original,
                new[] { reconnected, reconnected with { DevicePath = @"\\?\hid#duplicate" } }) is not null)
            throw new Exception("An ambiguous reconnect was accepted.");
        if (HidDeviceRecoveryMatcher.FindUniqueMatch(original,
                new[] { reconnected with { DeviceInstanceId = @"BTHENUM\OTHER_DEVICE" } }) is not null)
            throw new Exception("A different Bluetooth device was accepted as the reconnect.");
        if (HidDeviceRecoveryMatcher.FindUniqueMatch(original,
                new[] { reconnected with { UsagePage = 0x01, Usage = 0x06 } }) is not null)
            throw new Exception("A sibling keyboard collection was accepted as the mouse reconnect.");
        if (HidDeviceRecoveryMatcher.FindUniqueMatch(original with { DeviceInstanceId = string.Empty },
                new[] { reconnected }) is not null)
            throw new Exception("A reconnect without a PnP identity was accepted.");
    }

    static void MagicKeyboardMapPacketIsValidated()
    {
        var packet = MagicKeyboardFilterClient.CreateMapPacket(new[]
        {
            new MagicKeyboardMapRule(0x5B, 0x38, 0x0002, 0x0000)
        });
        Equal(264, packet.Length);
        Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(0, 4)));
        Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4, 4)));
        Equal((ushort)0x5B, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(8, 2)));
        Equal((ushort)0x38, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(10, 2)));
        Equal((ushort)0x0002, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(12, 2)));
        Equal((ushort)0x0000, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(14, 2)));

        try
        {
            _ = MagicKeyboardFilterClient.CreateMapPacket(
                Enumerable.Repeat(new MagicKeyboardMapRule(1, 2, 0, 0), 33).ToArray());
            throw new Exception("An over-capacity A1644 keyboard map was accepted.");
        }
        catch (ArgumentOutOfRangeException) { }

        try
        {
            _ = MagicKeyboardFilterClient.CreateMapPacket(
                new[] { new MagicKeyboardMapRule(0x5B, 0x38, 0x0001, 0) });
            throw new Exception("Unsupported keyboard input flags were accepted in an A1644 map.");
        }
        catch (ArgumentOutOfRangeException) { }
    }

    static void DriverArchiveRejectsTraversalAndDuplicatePaths()
    {
        var root = Path.Combine(Path.GetTempPath(), "MagicControlArchiveTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var traversalZip = Path.Combine(root, "traversal.zip");
            using (var stream = File.Create(traversalZip))
            using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("../escape.txt").Open()))
                writer.Write("bad");
            var traversalOutput = Path.Combine(root, "traversal-out");
            try
            {
                DriverPackageArchive.ExtractValidated(traversalZip, traversalOutput);
                throw new Exception("Driver archive path traversal was accepted.");
            }
            catch (InvalidDataException) { }

            var duplicateZip = Path.Combine(root, "duplicate.zip");
            using (var stream = File.Create(duplicateZip))
            using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("AMD64/driver.inf").Open())) writer.Write("one");
                using (var writer = new StreamWriter(archive.CreateEntry("amd64/DRIVER.INF").Open())) writer.Write("two");
            }
            var duplicateOutput = Path.Combine(root, "duplicate-out");
            try
            {
                DriverPackageArchive.ExtractValidated(duplicateZip, duplicateOutput);
                throw new Exception("Case-colliding driver archive paths were accepted.");
            }
            catch (InvalidDataException) { }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    static void DriverArchiveExtractsValidPackage()
    {
        var root = Path.Combine(Path.GetTempPath(), "MagicControlArchiveTests", Guid.NewGuid().ToString("N"));
        var archivePath = Path.Combine(root, "valid.zip");
        var output = Path.Combine(root, "output");
        Directory.CreateDirectory(root);
        try
        {
            using (var stream = File.Create(archivePath))
            using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("AMD64/AmtPtpDevice.inf").Open()))
                    writer.Write("[Version]");
                using (var writer = new StreamWriter(archive.CreateEntry("AMD64/driver.cat").Open()))
                    writer.Write("catalog");
                using (var writer = new StreamWriter(archive.CreateEntry("AMD64/driver.sys").Open()))
                    writer.Write("binary");
            }

            DriverPackageArchive.ExtractValidated(archivePath, output);
            if (!File.Exists(Path.Combine(output, "AMD64", "AmtPtpDevice.inf")) ||
                File.ReadAllText(Path.Combine(output, "AMD64", "driver.sys")) != "binary")
                throw new Exception("A valid driver package did not extract correctly.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    static void GestureActionsAreOptInByDefault()
    {
        var settings = new AppSettings();
        if (settings.EnableGestureActions)
            throw new Exception("Windows gesture injection must be disabled by default.");
        if (settings.EnableA1644AppleModifierMap)
            throw new Exception("A1644 keyboard remapping must remain disabled until explicitly applied.");
    }
    static byte[] ReportWithContact(int x)
    {
        var report = new byte[22]; report[0] = 0x12;
        Encode12Bit(x, 0, report.AsSpan(14, 8));
        return report;
    }
    static long frameTimestamp;
    static TouchFrame Frame(params TouchPoint[] points) => FrameAt(Interlocked.Increment(ref frameTimestamp) * 10_000, points);
    static TouchFrame FrameAt(long timestamp100ns, params TouchPoint[] points) => new(MagicMouseModel.Generation2,MouseButtons.None,0,0,points,timestamp100ns);
    static TouchPoint P(byte id,int x,int y) => new(id,x,y,30,20,10,0,0x40);
    static void Equal<T>(T expected,T actual){if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new Exception($"Expected {expected}, got {actual}.");}
}
