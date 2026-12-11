using System.Runtime.InteropServices;
namespace CckMc.Desktop;
internal static class NativeTypography
{
    const uint WM_SETFONT=0x0030,WM_GETFONT=0x0031;
    // Keep HFONT ownership with WinForms. A fresh logical font is assigned through Control.Font;
    // no borrowed or disposed GDI handle is passed to native windows.
    internal static void Apply(Control control,Font font)
    {
        if(!control.IsHandleCreated)return;
        // Recreate the managed Font object assignment only when necessary; native controls
        // normally update WM_SETFONT automatically on a FontChanged event.
        control.Font=font;
        control.Invalidate();
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd,uint msg,IntPtr wParam,IntPtr lParam);
    [DllImport("gdi32.dll",EntryPoint="GetObjectW")]
    static extern int GetObject(IntPtr h,int count,IntPtr buffer);
    internal static void Verify(Control control,float minPoints)
    {
        if(control.Font.SizeInPoints<minPoints-0.25f)
            throw new InvalidOperationException("Logical font too small: "+control.AccessibleName+" "+control.Font.SizeInPoints);
        if(control is not (TextBox or ComboBox or DateTimePicker)||!control.IsHandleCreated)return;
        var font=SendMessage(control.Handle,WM_GETFONT,IntPtr.Zero,IntPtr.Zero);
        if(font==IntPtr.Zero)return; // Some themed controls do not expose an HFONT.
        var buffer=Marshal.AllocHGlobal(128);
        try{
            if(GetObject(font,128,buffer)>0){
                int height=Math.Abs(Marshal.ReadInt32(buffer));
                int min=(int)Math.Floor(minPoints*control.DeviceDpi/72f*0.75f);
                if(height<min)throw new InvalidOperationException("Native font too small: "+control.AccessibleName+" "+height+"px, expected at least "+min);
            }
        }finally{Marshal.FreeHGlobal(buffer);}
    }
}
