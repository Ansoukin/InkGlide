using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using PathShape = Avalonia.Controls.Shapes.Path;

namespace InkGlide.Desktop.Controls;

public static class BoardVectorIcons
{
    public const string Gesture =
        "M9.5,2.5 C10.3,2.5 11,3.2 11,4 V11 H12 V6.2 C12,5.4 12.7,4.7 13.5,4.7 C14.3,4.7 15,5.4 15,6.2 V11 H16 V7.4 C16,6.6 16.7,5.9 17.5,5.9 C18.3,5.9 19,6.6 19,7.4 V11 H19.5 C20.3,11 21,11.7 21,12.5 V15.2 C21,19.1 17.9,22 14,22 H11.5 C9.2,22 7.2,20.8 6,18.8 L3.2,13.6 C2.8,12.8 3.1,11.8 3.9,11.4 C4.6,11 5.5,11.2 6,11.9 L8,14.2 V4 C8,3.2 8.7,2.5 9.5,2.5 Z M3.2,6.2 C4.4,5.1 5.8,4.3 7.3,3.8 L6.8,2.2 C5,2.8 3.4,3.8 2,5.1 Z M16.4,3.6 C17.8,4.1 19.1,4.9 20.2,5.9 L21.4,4.7 C20.1,3.5 18.6,2.6 16.9,2 Z";

    public const string Background =
        "M12,2.5 A9.5,9.5 0 1,0 12,21.5 A9.5,9.5 0 1,0 12,2.5 Z M12,4.5 A7.5,7.5 0 0,1 12,19.5 Z";

    public const string Select =
        "M5.5,2.8 L19.8,12.2 C20.4,12.6 20.2,13.5 19.5,13.6 L13.8,14.2 L17.2,19.8 C17.5,20.3 17.3,20.9 16.8,21.2 L15.2,22.1 C14.7,22.4 14.1,22.2 13.8,21.7 L10.5,16.1 L7.4,20.1 C6.9,20.7 6,20.4 5.9,19.7 L4.6,3.6 C4.5,2.9 5,2.4 5.5,2.8 Z";

    public const string LassoSelect =
        "M3.5,4.5 C3.5,3.7 4.2,3 5,3 H8 V5 H5.5 V7.5 H3.5 Z M10.5,3 H14.5 V5 H10.5 Z M17,3 H19 C19.8,3 20.5,3.7 20.5,4.5 V7.5 H18.5 V5 H17 Z M3.5,10 H5.5 V14 H3.5 Z M18.5,10 H20.5 V12.2 H18.5 Z M3.5,16.5 H5.5 V18.5 H8 V20.5 H5 C4.2,20.5 3.5,19.8 3.5,19 Z M12.2,11.6 L21.4,16.2 C22,16.5 21.8,17.4 21.2,17.5 L17.4,18.2 L16.2,21.7 C15.9,22.3 15,22.2 14.8,21.5 L11.5,12.4 C11.3,11.8 11.7,11.3 12.2,11.6 Z";

    public const string ClearAndMouse =
        "M4.6,2.8 L14.4,9.6 C15,10 14.8,10.9 14.1,11 L10.3,11.5 L12.5,15.3 C12.8,15.8 12.6,16.4 12.1,16.7 L10.9,17.4 C10.4,17.7 9.8,17.5 9.5,17 L7.3,13.1 L5.3,15.7 C4.8,16.3 3.9,16 3.8,15.3 L3.6,3.5 C3.6,2.8 4.1,2.4 4.6,2.8 Z M14.2,14.5 H20.8 V16.2 H14.2 Z M15,17 H20 L19.4,21.3 C19.3,21.8 18.9,22.2 18.4,22.2 H16.6 C16.1,22.2 15.7,21.8 15.6,21.3 Z M16.3,13.2 H18.7 L19.2,14.2 H15.8 Z";

    public const string Pen =
        "M16.8,2.6 L21.4,7.2 C22,7.8 22,8.7 21.4,9.3 L10.4,20.3 L4.7,14.6 L15.7,3.6 C16,3.3 16.4,2.2 16.8,2.6 Z M3.6,15.8 L9.2,21.4 L2.9,22.2 C2.3,22.3 1.7,21.7 1.8,21.1 Z";

    public const string Freeze =
        "M11,2 H13 V5.8 L15.7,3.1 L17.1,4.5 L13,8.6 V11 H15.4 L19.5,6.9 L20.9,8.3 L18.2,11 H22 V13 H18.2 L20.9,15.7 L19.5,17.1 L15.4,13 H13 V15.4 L17.1,19.5 L15.7,20.9 L13,18.2 V22 H11 V18.2 L8.3,20.9 L6.9,19.5 L11,15.4 V13 H8.6 L4.5,17.1 L3.1,15.7 L5.8,13 H2 V11 H5.8 L3.1,8.3 L4.5,6.9 L8.6,11 H11 V8.6 L6.9,4.5 L8.3,3.1 L11,5.8 Z";

    public const string Roaming =
        "M11.2,2 C12,2 12.6,2.6 12.6,3.4 V10.5 H13.5 V4.4 C13.5,3.6 14.1,3 14.9,3 C15.7,3 16.3,3.6 16.3,4.4 V10.5 H17.2 V6.2 C17.2,5.4 17.8,4.8 18.6,4.8 C19.4,4.8 20,5.4 20,6.2 V14.6 C20,18.8 16.8,22 12.6,22 H11.2 C8.8,22 6.8,20.6 5.6,18.4 L3.2,13.6 C2.8,12.8 3.2,11.8 4,11.5 C4.8,11.2 5.6,11.5 6.1,12.2 L7.6,14.1 V5.2 C7.6,4.4 8.2,3.8 9,3.8 C9.8,3.8 10.4,4.4 10.4,5.2 V10.5 H10.4 V3.4 C10.4,2.6 10.5,2 11.2,2 Z";

    public const string Eraser =
        "M14.8,3.2 L20.8,9.2 C21.8,10.2 21.8,11.8 20.8,12.8 L12.2,21.4 C11.6,22 10.8,22 10.2,21.4 L3.2,14.4 C2.2,13.4 2.2,11.8 3.2,10.8 L11.8,2.2 C12.8,1.2 13.8,2.2 14.8,3.2 Z M7.5,11.2 L4.9,13.8 L10.2,19.1 L12.8,16.5 Z";

    public const string StrokeEraser =
        "M13.6,3.1 L20.4,9.9 C21.4,10.9 21.4,12.5 20.4,13.5 L14.9,19 H21.2 C21.7,19 22.2,19.4 22.2,20 C22.2,20.6 21.7,21 21.2,21 H7.4 C6.9,21 6.5,20.8 6.2,20.5 L2.6,16.9 C1.6,15.9 1.6,14.3 2.6,13.3 L10,5.9 L10.7,5.2 L12.2,3.7 C12.6,3.3 13.1,2.6 13.6,3.1 Z M4.7,14.8 L7.9,18 H12.4 L13.8,16.6 L8.1,10.9 L4.7,14.3 C4.4,14.5 4.4,14.6 4.7,14.8 Z";

    public const string Shapes =
        "M12,2.5 L17.8,11.5 H6.2 Z M6.5,13 A4.5,4.5 0 1,0 6.5,22 A4.5,4.5 0 1,0 6.5,13 Z M13.5,13.2 H21.5 V21.2 H13.5 Z";

    public const string InsertFile =
        "M4,4 H20 C21.1,4 22,4.9 22,6 V18 C22,19.1 21.1,20 20,20 H4 C2.9,20 2,19.1 2,18 V6 C2,4.9 2.9,4 4,4 Z M4,6 V16.2 L8.8,11.4 L12.8,15.4 L15.8,12.4 L20,16.6 V6 Z M8.5,8 A1.6,1.6 0 1,0 8.5,11.2 A1.6,1.6 0 1,0 8.5,8 Z";

    public const string Undo =
        "M9.8,5.2 L3.4,10.8 C2.9,11.2 2.9,12 3.4,12.4 L9.8,18 C10.5,18.6 11.6,18.1 11.6,17.2 V14.2 C15.4,14.3 18.2,15.6 20,18.5 C20.4,19.1 21.3,18.8 21.2,18 C20.6,12.3 16.7,9.1 11.6,8.9 V6 C11.6,5.1 10.5,4.6 9.8,5.2 Z";

    public const string Redo =
        "M14.2,5.2 L20.6,10.8 C21.1,11.2 21.1,12 20.6,12.4 L14.2,18 C13.5,18.6 12.4,18.1 12.4,17.2 V14.2 C8.6,14.3 5.8,15.6 4,18.5 C3.6,19.1 2.7,18.8 2.8,18 C3.4,12.3 7.3,9.1 12.4,8.9 V6 C12.4,5.1 13.5,4.6 14.2,5.2 Z";

    public const string Tools =
        "M3.5,3.5 H10.5 V10.5 H3.5 Z M13.5,3.5 H20.5 V10.5 H13.5 Z M3.5,13.5 H10.5 V20.5 H3.5 Z M13.5,13.5 H20.5 V20.5 H13.5 Z";

    public const string ExitCircle =
        "M12,2.5 A9.5,9.5 0 1,0 12,21.5 A9.5,9.5 0 1,0 12,2.5 Z M8.5,7.1 L12,10.6 L15.5,7.1 L16.9,8.5 L13.4,12 L16.9,15.5 L15.5,16.9 L12,13.4 L8.5,16.9 L7.1,15.5 L10.6,12 L7.1,8.5 Z";

    public const string ExitDoor =
        "M4,3 H13 C14.1,3 15,3.9 15,5 V8 H13 V5 H6 V19 H13 V16 H15 V19 C15,20.1 14.1,21 13,21 H4 C2.9,21 2,20.1 2,19 V5 C2,3.9 2.9,3 4,3 Z M16.4,7.6 L21.2,12 L16.4,16.4 V13.4 H10 V10.6 H16.4 Z";

    public const string PrevPage =
        "M11.4,4.6 L4.2,11.2 C3.7,11.6 3.7,12.4 4.2,12.8 L11.4,19.4 L13.1,17.6 L8.4,13.3 H20 V10.7 H8.4 L13.1,6.4 Z";

    public const string NextPage =
        "M12.6,4.6 L19.8,11.2 C20.3,11.6 20.3,12.4 19.8,12.8 L12.6,19.4 L10.9,17.6 L15.6,13.3 H4 V10.7 H15.6 L10.9,6.4 Z";

    public const string NewPage =
        "M6,2.5 H14.5 L19.5,7.5 V19.5 C19.5,20.6 18.6,21.5 17.5,21.5 H6 C4.9,21.5 4,20.6 4,19.5 V4.5 C4,3.4 4.9,2.5 6,2.5 Z M6,4.5 V19.5 H17.5 V8.5 H13.5 V4.5 Z M11,10.5 H13 V13.5 H16 V15.5 H13 V18.5 H11 V15.5 H8 V13.5 H11 Z";

    public const string VideoBooth =
        "M3.5,5.5 H14.5 C15.6,5.5 16.5,6.4 16.5,7.5 V9.6 L20.6,6.8 C21.2,6.4 22,6.8 22,7.6 V16.4 C22,17.2 21.2,17.6 20.6,17.2 L16.5,14.4 V16.5 C16.5,17.6 15.6,18.5 14.5,18.5 H3.5 C2.4,18.5 1.5,17.6 1.5,16.5 V7.5 C1.5,6.4 2.4,5.5 3.5,5.5 Z M3.5,7.5 V16.5 H14.5 V7.5 Z";

    public const string BoothCapture =
        "M8.5,4.5 H15.5 L17.2,6.8 H20 C21.1,6.8 22,7.7 22,8.8 V18.2 C22,19.3 21.1,20.2 20,20.2 H4 C2.9,20.2 2,19.3 2,18.2 V8.8 C2,7.7 2.9,6.8 4,6.8 H6.8 Z M4,8.8 V18.2 H20 V8.8 H16.2 L14.5,6.5 H9.5 L7.8,8.8 Z M12,9.8 A3.8,3.8 0 1,0 12,17.4 A3.8,3.8 0 1,0 12,9.8 Z M12,11.6 A2,2 0 1,1 12,15.6 A2,2 0 1,1 12,11.6 Z";

    public const string BoothRotate =
        "M12,4 A8,8 0 1,0 19.6,14.5 L17.6,13.9 A6,6 0 1,1 12,6 V9.2 L17.2,5.1 L12,1 Z";

    public const string BoothCorrection =
        "M5.5,3 H18.5 C19.3,3 20,3.7 20,4.5 V19.5 C20,20.3 19.3,21 18.5,21 H5.5 C4.7,21 4,20.3 4,19.5 V4.5 C4,3.7 4.7,3 5.5,3 Z M6,5 V19 H18 V5 Z M8,8 H16 V10 H10 V16 H8 Z M14,14 H16 V16 H14 Z";

    public const string BoothImport =
        "M4,3.5 H20 C21.1,3.5 22,4.4 22,5.5 V18.5 C22,19.6 21.1,20.5 20,20.5 H4 C2.9,20.5 2,19.6 2,18.5 V5.5 C2,4.4 2.9,3.5 4,3.5 Z M4,5.5 V15.8 L9,10.8 L13.2,15 L16.2,12 L20,15.8 V5.5 Z M11,8 H13 V10 H15 V12 H13 V14 H11 V12 H9 V10 H11 Z";

    public const string BoothScan =
        "M6,2.5 H14.5 L19.5,7.5 V19.5 C19.5,20.6 18.6,21.5 17.5,21.5 H6 C4.9,21.5 4,20.6 4,19.5 V4.5 C4,3.4 4.9,2.5 6,2.5 Z M6,4.5 V19.5 H17.5 V8.5 H13.5 V4.5 Z M8,11 H15.5 V12.8 H8 Z M8,14.5 H15.5 V16.3 H8 Z";

    public const string BoothMenu =
        "M3,6 H9 V4.5 H11 V9.5 H9 V8 H3 Z M13,6 H21 V8 H13 Z M3,11 H14 V9.5 H16 V14.5 H14 V13 H3 Z M18,11 H21 V13 H18 Z M3,16 H7 V14.5 H9 V19.5 H7 V18 H3 Z M11,16 H21 V18 H11 Z";

    public const string BoothAlbumExpand =
        "M12,7.2 L4.6,14.6 L6.2,16.2 L12,10.4 L17.8,16.2 L19.4,14.6 Z";

    public const string MenuTimer =
        "M9.5,2 H14.5 V4 H13 V5.1 A8,8 0 1,1 5.2,9.2 L7,10.1 A6,6 0 1,0 12,7 C10.4,7 9,7.6 7.9,8.7 L6.5,7.3 C7.7,6.1 9.2,5.3 11,5.1 V4 H9.5 Z M11,9 H13 V13.2 L15.8,15 L14.7,16.6 L11,14.2 Z";

    public const string MenuRandomDraw =
        "M3,7 H7.4 C9.1,7 10.6,7.9 11.5,9.3 L12,10.1 L12.5,9.3 C13.4,7.9 14.9,7 16.6,7 H18.2 L16.4,5.2 L17.8,3.8 L22,8 L17.8,12.2 L16.4,10.8 L18.2,9 H16.6 C15.6,9 14.7,9.5 14.2,10.4 L13.2,12 L14.2,13.6 C14.7,14.5 15.6,15 16.6,15 H18.2 L16.4,13.2 L17.8,11.8 L22,16 L17.8,20.2 L16.4,18.8 L18.2,17 H16.6 C14.9,17 13.4,16.1 12.5,14.7 L12,13.9 L11.5,14.7 C10.6,16.1 9.1,17 7.4,17 H3 V15 H7.4 C8.4,15 9.3,14.5 9.8,13.6 L10.8,12 L9.8,10.4 C9.3,9.5 8.4,9 7.4,9 H3 Z";

    public const string MenuSingleDraw =
        "M3,3 H8.5 V5 H5 V8.5 H3 Z M15.5,3 H21 V8.5 H19 V5 H15.5 Z M3,15.5 H5 V19 H8.5 V21 H3 Z M19,15.5 H21 V21 H15.5 V19 H19 Z M12,7.2 A2.8,2.8 0 1,0 12,12.8 A2.8,2.8 0 1,0 12,7.2 Z M12,9 A1,1 0 1,1 12,11 A1,1 0 1,1 12,9 Z M7.5,16.5 C7.5,14.5 9.5,13.5 12,13.5 C14.5,13.5 16.5,14.5 16.5,16.5 V17.5 H7.5 Z";

    public const string MenuSave =
        "M4,3 H16.8 L21,7.2 V19.5 C21,20.3 20.3,21 19.5,21 H4.5 C3.7,21 3,20.3 3,19.5 V4.5 C3,3.7 3.7,3 4.5,3 Z M5,5 V19 H7.5 V13.5 C7.5,12.7 8.2,12 9,12 H15 C15.8,12 16.5,12.7 16.5,13.5 V19 H19 V8 L16,5 H15 V9 H8 V5 Z M9.5,14 V19 H14.5 V14 Z M10,5 V7.2 H13 V5 Z";

    public const string MenuOpen =
        "M3,4.5 H9.4 L11.4,6.8 H19.5 C20.3,6.8 21,7.5 21,8.3 V10 H5.8 L3.2,17.2 V6 C3.2,5.1 3,4.5 3,4.5 Z M5,6.5 V12.5 L6.6,9 H19 V8.8 H10.5 L8.5,6.5 Z M6.6,11 H21.6 L19.2,19.2 C19,19.8 18.5,20.2 17.8,20.2 H4.2 C3.4,20.2 2.8,19.5 3.1,18.7 Z M8,13 L5.6,18.2 H17.4 L19.1,13 Z";

    public const string MenuExport =
        "M12,3 L7.2,7.8 L8.6,9.2 L11,6.8 V15 H13 V6.8 L15.4,9.2 L16.8,7.8 Z M4,14 H6 V19 H18 V14 H20 V19.5 C20,20.3 19.3,21 18.5,21 H5.5 C4.7,21 4,20.3 4,19.5 Z";

    public const string MenuScreenshot = BoothCapture;

    public const string MenuDisplay =
        "M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M12,5 A7,7 0 1,1 12,19 A7,7 0 1,1 12,5 Z M11,7.5 H13 V12.2 L16,14 L15,15.7 L11,13.2 Z";

    public const string MenuSettings =
        "M12,2.2 L20.5,7.1 V16.9 L12,21.8 L3.5,16.9 V7.1 Z M12,4.5 L5.5,8.2 V15.8 L12,19.5 L18.5,15.8 V8.2 Z M12,8.5 A3.5,3.5 0 1,0 12,15.5 A3.5,3.5 0 1,0 12,8.5 Z M12,10.5 A1.5,1.5 0 1,1 12,13.5 A1.5,1.5 0 1,1 12,10.5 Z";

    public const string MenuRadialBall =
        "M12,2.5 A9.5,9.5 0 1,0 12,21.5 A9.5,9.5 0 1,0 12,2.5 Z M12,4.5 A7.5,7.5 0 1,1 12,19.5 A7.5,7.5 0 1,1 12,4.5 Z M12,8.2 A3.8,3.8 0 1,0 12,15.8 A3.8,3.8 0 1,0 12,8.2 Z";

    public const string ClassicWhiteboard =
        "M4,4.5 H20 C21.1,4.5 22,5.4 22,6.5 V17.5 C22,18.6 21.1,19.5 20,19.5 H4 C2.9,19.5 2,18.6 2,17.5 V6.5 C2,5.4 2.9,4.5 4,4.5 Z M4.2,6.7 V17.3 H19.8 V6.7 Z M12.2,14.8 H18.2 V16.4 H12.2 Z";

    public const string ClassicHideEye =
        "M3.7,2.3 L21.7,20.3 L20.3,21.7 L17.4,18.8 C15.8,19.5 14,19.9 12,19.9 C6.5,19.9 2.3,15.8 1.2,12 C1.8,9.9 3.3,7.9 5.3,6.4 L2.3,3.7 Z M12,6.1 C10.9,6.1 9.9,6.3 9,6.6 L10.7,8.3 C11.1,8.1 11.5,8 12,8 C14.2,8 16,9.8 16,12 C16,12.5 15.9,12.9 15.7,13.3 L19.1,16.7 C20.6,15.4 21.8,13.8 22.4,12 C21.2,8.4 17.2,6.1 12,6.1 Z M6.8,7.9 C5.1,9 3.9,10.4 3.3,12 C4.4,15 7.7,17.8 12,17.8 C13.4,17.8 14.7,17.5 15.8,17 L13.8,15 C13.3,15.4 12.7,15.6 12,15.6 C9.8,15.6 8,13.8 8,11.6 C8,10.9 8.2,10.3 8.6,9.8 Z";

    public const string ClassicClearTrash =
        "M8.5,2.8 H15.5 L16.6,4.8 H20.2 V6.8 H3.8 V4.8 H7.4 Z M5.5,8.2 H18.5 L17.4,19.6 C17.3,20.5 16.5,21.2 15.6,21.2 H8.4 C7.5,21.2 6.7,20.5 6.6,19.6 Z M9.4,10.6 V18.2 H11.2 V10.6 Z M12.8,10.6 V18.2 H14.6 V10.6 Z";

    public const string ClassicToolsGrid =
        "M4.5,3.5 H9.5 C10.3,3.5 11,4.2 11,5 V10 C11,10.8 10.3,11.5 9.5,11.5 H4.5 C3.7,11.5 3,10.8 3,10 V5 C3,4.2 3.7,3.5 4.5,3.5 Z M5,5.5 V9.5 H9 V5.5 Z M14.5,3.5 H19.5 C20.3,3.5 21,4.2 21,5 V10 C21,10.8 20.3,11.5 19.5,11.5 H14.5 C13.7,11.5 13,10.8 13,10 V5 C13,4.2 13.7,3.5 14.5,3.5 Z M15,5.5 V9.5 H19 V5.5 Z M4.5,13 H9.5 C10.3,13 11,13.7 11,14.5 V19.5 C11,20.3 10.3,21 9.5,21 H4.5 C3.7,21 3,20.3 3,19.5 V14.5 C3,13.7 3.7,13 4.5,13 Z M5,15 V19 H9 V15 Z M14.5,13 H19.5 C20.3,13 21,13.7 21,14.5 V19.5 C21,20.3 20.3,21 19.5,21 H14.5 C13.7,21 13,20.3 13,19.5 V14.5 C13,13.7 13.7,13 14.5,13 Z M15,15 V19 H19 V15 Z";

    public const string CloseCrossBold =
        "M5.7,4.3 L12,10.6 L18.3,4.3 L19.7,5.7 L13.4,12 L19.7,18.3 L18.3,19.7 L12,13.4 L5.7,19.7 L4.3,18.3 L10.6,12 L4.3,5.7 Z";

    public const string SelClone =
        "M8,3 H18.5 C19.3,3 20,3.7 20,4.5 V16.5 C20,17.3 19.3,18 18.5,18 H8 C7.2,18 6.5,17.3 6.5,16.5 V4.5 C6.5,3.7 7.2,3 8,3 Z M8.5,5 V16 H18 V5 Z M4.5,7 H5.5 V19 H15.5 V20.5 H5 C4.2,20.5 3.5,19.8 3.5,19 V8 C3.5,7.4 3.9,7 4.5,7 Z";

    public const string SelCloneNewPage =
        "M6,3 H15.5 C16.3,3 17,3.7 17,4.5 V11.2 A5,5 0 0,0 15,11.6 V5 H7.5 V16 H11.6 A5,5 0 0,0 11.2,18 H6 C5.2,18 4.5,17.3 4.5,16.5 V4.5 C4.5,3.7 5.2,3 6,3 Z M16.5,12 A4.5,4.5 0 1,0 16.5,21 A4.5,4.5 0 1,0 16.5,12 Z M15.7,14 H17.3 V15.7 H19 V17.3 H17.3 V19 H15.7 V17.3 H14 V15.7 H15.7 Z";

    public const string SelRotateArc =
        "M12.8,4.2 A6.8,6.8 0 1,1 7.2,14.8 L8.7,13.7 A5,5 0 1,0 12.8,6 V8.3 L16.6,5.2 L12.8,2.1 Z";

    public const string SelFlipH =
        "M11.2,4 H12.8 V20 H11.2 Z M9.5,5.2 L3.5,19 H9.5 Z M14.5,5.2 V19 H20.5 Z M16.1,11.5 L18.3,17.3 H16.1 Z";

    public const string SelFlipV =
        "M4,11.2 H20 V12.8 H4 Z M5.2,9.5 L19,3.5 V9.5 Z M5.2,14.5 H19 V20.5 Z M11.5,16.1 L17.3,18.3 V16.1 Z";

    public const string SelDelete =
        "M8.5,3 H15.5 L16.5,5 H20 V7 H4 V5 H7.5 Z M6,8.5 H18 L17.1,19.5 C17,20.4 16.3,21 15.4,21 H8.6 C7.7,21 7,20.4 6.9,19.5 Z M9.5,11 V18 H11.2 V11 Z M12.8,11 V18 H14.5 V11 Z";

    public const string SelMore =
        "M5.5,10.2 A1.8,1.8 0 1,0 5.5,13.8 A1.8,1.8 0 1,0 5.5,10.2 Z M12,10.2 A1.8,1.8 0 1,0 12,13.8 A1.8,1.8 0 1,0 12,10.2 Z M18.5,10.2 A1.8,1.8 0 1,0 18.5,13.8 A1.8,1.8 0 1,0 18.5,10.2 Z";

    public static Viewbox CreateIcon(string pathData, double size, IBrush? fill = null)
    {
        var path = new PathShape
        {
            Data = Geometry.Parse(pathData),
            Fill = fill ?? Brushes.Black,
            Stretch = Stretch.None
        };
        var canvas = new Canvas
        {
            Width = 24,
            Height = 24
        };
        canvas.Children.Add(path);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = canvas
        };
    }

    public static void SetIconFill(Viewbox viewbox, IBrush fill)
    {
        if (viewbox.Child is Canvas canvas && canvas.Children.Count > 0 && canvas.Children[0] is PathShape path)
        {
            path.Fill = fill;
        }
    }

    public static void SetIconData(Viewbox viewbox, string pathData)
    {
        if (viewbox.Child is Canvas canvas && canvas.Children.Count > 0 && canvas.Children[0] is PathShape path)
        {
            path.Data = Geometry.Parse(pathData);
        }
    }

    public static Grid CreateRotateBadgeIcon(string angleText, IBrush fill)
    {
        var grid = new Grid { Width = 26, Height = 24 };
        var arc = CreateIcon(SelRotateArc, 20, fill);
        arc.HorizontalAlignment = HorizontalAlignment.Right;
        arc.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(arc);

        var badge = new TextBlock
        {
            Text = angleText,
            FontSize = 9.5,
            FontWeight = FontWeight.Bold,
            Foreground = fill,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, -1)
        };
        grid.Children.Add(badge);
        return grid;
    }
}
