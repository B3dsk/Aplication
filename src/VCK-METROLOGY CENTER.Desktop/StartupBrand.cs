using System.Drawing.Drawing2D;

namespace CckMc.Desktop;

internal static class StartupBrand
{
#if VCK_PREVIEW
    internal const string DataFolder="VCK-Metrology-Preview";
    const string Channel="DEV PREVIEW";
#else
#if VCK_DEMO
    internal const string DataFolder="VCK-MC-Management-Demo";
    const string Channel="DEMO";
#else
    internal const string DataFolder="VCK-MC";
    const string Channel="DEV";
#endif
#endif
    internal static string Version=>typeof(StartupBrand).Assembly.GetName().Version!.ToString(3);
    internal static readonly Color Ink=Color.FromArgb(8,27,65);
    internal static readonly Color Blue=Color.FromArgb(24,78,185);

    internal static Panel Header(int height)
    {
        var panel=new Panel{Dock=DockStyle.Fill,BackColor=Ink,Margin=Padding.Empty,Height=height};
        using var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var logo=icon?.ToBitmap();
        panel.Disposed+=(_,_)=>logo?.Dispose();
        panel.SizeChanged+=(_,_)=>panel.Invalidate();
        panel.Paint+=(_,e)=>{
            int w=panel.Width,h=panel.Height;
            if(w<2||h<2)return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var wash=new LinearGradientBrush(panel.ClientRectangle,Color.FromArgb(4,20,61),Color.FromArgb(15,69,142),20f);
            g.FillRectangle(wash,panel.ClientRectangle);
            // Graduated dial, drawn in device pixels for each monitor.
            float scale=Math.Min(w/460f,h/138f);
            var state=g.Save();
            g.TranslateTransform(w-26*scale,h*.58f);
            using var tick=new Pen(Color.FromArgb(120,126,207,255),1.5f*scale);
            for(int i=0;i<80;i++){
                g.DrawLine(tick,58*scale,0,(i%5==0?76:65)*scale,0);
                g.RotateTransform(4.5f);
            }
            using var pointer=new Pen(Color.FromArgb(85,226,223),3*scale);
            g.DrawLine(pointer,0,0,-38*scale,-29*scale);
            g.Restore(state);
            g.TranslateTransform(26*scale,h/2f);
            if(logo!=null)g.DrawImage(logo,0,-30*scale,60*scale,60*scale);
            using var title=new Font("Segoe UI",18*scale,FontStyle.Bold,GraphicsUnit.Pixel);
            using var version=new Font("Segoe UI",13*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            using var cyan=new SolidBrush(Color.FromArgb(142,226,252));
            g.DrawString("VCK-METROLOGY CENTER",title,Brushes.White,76*scale,-25*scale);
            g.DrawString($"{Channel}   /   v{Version}",version,cyan,77*scale,4*scale);
        };
        return panel;
    }

    internal static void ShowSplash()
    {
        UiLanguage.Load();
        using var splash=new Form{StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.None,
            AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),ClientSize=new Size(500,210),
            BackColor=Ink,ShowInTaskbar=false};
        splash.Controls.Add(Header(160));
        splash.Controls.Add(new Label{Dock=DockStyle.Bottom,Height=46,Padding=new Padding(28,0,0,0),
            ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft,Text=UiLanguage.T("Spúšťam aplikáciu…")});
        splash.Controls.Add(new ProgressBar{Dock=DockStyle.Bottom,Height=5,Style=ProgressBarStyle.Marquee});
        using var timer=new System.Windows.Forms.Timer{Interval=950};
        timer.Tick+=(_,_)=>splash.Close();
        splash.Shown+=(_,_)=>timer.Start();
        splash.ShowDialog();
    }
}

internal sealed class LoginWindow : Form
{
    readonly TextBox name=new(){Text="admin",MaxLength=500};
    readonly TextBox secret=new(){UseSystemPasswordChar=true,MaxLength=256};
    readonly CheckBox reveal=new(){Text="Zobraziť heslo",AutoSize=true};
    readonly ComboBox language=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Font heading=new("Segoe UI",18,FontStyle.Bold);
    internal string Username=>name.Text.Trim();
    internal string Password=>secret.Text;
    internal void ResetSecret(){reveal.Checked=false;secret.Clear();ActiveControl=secret;}

#if !VCK_DEMO
    readonly CheckBox remember=new(){Text="Zapamätať spoločný účet na 30 dní",AutoSize=true};
    readonly Label connection=new(){AutoSize=true,MaximumSize=new Size(390,0)};
    readonly Button reconnect=new(){Text="Skúsiť pripojenie znova",AutoSize=true,Visible=false,DialogResult=DialogResult.Retry};
    readonly Button mapping=new(){Text="Vybrať / zmeniť SharePoint priečinok",AutoSize=true,MinimumSize=new Size(0,44),Visible=false,DialogResult=DialogResult.Abort};
    internal void AllowMapping()=>mapping.Visible=true;
    internal bool Remember=>remember.Checked;
    internal void Connection(string message,bool reader,bool retry=false)
    {
        connection.Text=message;
        reconnect.Visible=retry;
        remember.Visible=reader;
        if(!reader)remember.Checked=false;
    }
#endif
    internal LoginWindow()
    {
        Text=$"Prihlásenie do VCK-METROLOGY CENTER • v{StartupBrand.Version} • Build {DesktopUpdates.Installed}";
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(480,570);
        BackColor=Color.White;
        ForeColor=StartupBrand.Ink;
        AutoScroll=true;
        AutoSize=false;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        MinimizeBox=false;
        var card=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,RowCount=0,Margin=Padding.Empty};
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        Controls.Add(card);
        void Row(Control control,int top=0,int inset=34)
        {
            control.Margin=new Padding(inset,top,inset,0);
            control.Dock=DockStyle.Top;
            control.TabIndex=card.RowCount;
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.Controls.Add(control,0,card.RowCount++);
        }
        Row(StartupBrand.Header(140),0,0);
        Row(new Label{Text="Prihlásenie",Font=heading,AutoSize=true},18);
        void Field(string caption,Control control){
            Row(new Label{Text=caption,AutoSize=true},12);
            Row(control,4);
        }
        Field("Používateľské meno *",name);
        Field("Heslo *",secret);
        Row(reveal,9);
#if !VCK_DEMO
        Row(remember,6);
        Row(connection,6);
        Row(reconnect,4);
        Row(mapping,10);
        card.SizeChanged+=(_,_)=>connection.MaximumSize=new Size(Math.Max(100,card.ClientSize.Width-connection.Margin.Horizontal),0);
#endif
        reveal.CheckedChanged+=(_,_)=>secret.UseSystemPasswordChar=!reveal.Checked;
        var submit=new Button{Text="Prihlásiť",DialogResult=DialogResult.OK,AutoSize=true,MinimumSize=new Size(0,44),FlatStyle=FlatStyle.Flat,
            BackColor=StartupBrand.Blue,ForeColor=Color.White,UseVisualStyleBackColor=false};
        submit.FlatAppearance.BorderSize=0;
        submit.FlatAppearance.MouseOverBackColor=StartupBrand.Ink;
        Row(submit,16);
        AcceptButton=submit;
        language.Items.AddRange(["Slovenčina (SK)","English (EN)","Čeština (CZ)"]);
        language.SelectedIndex=UiLanguage.Current switch{"en"=>1,"cs"=>2,_=>0};
        Field("Jazyk",language);
        card.Padding=new Padding(0,0,0,20);
        void Translate(){
            UiLanguage.Apply(this);
            name.AccessibleName=UiLanguage.T("Používateľské meno *");
            secret.AccessibleName=UiLanguage.T("Heslo *");
            language.AccessibleName=UiLanguage.T("Jazyk");
        }
        Translate();
        language.SelectedIndexChanged+=(_,_)=>{
            if(language.SelectedIndex<0)return;
            try{UiLanguage.Change(new[]{"sk","en","cs"}[language.SelectedIndex]);Translate();}
            catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        };
        Load+=(_,_)=>{
            var area=Screen.FromControl(this).WorkingArea;
            MinimumSize=Size.Empty;
            MaximumSize=Size.Empty;
#if VCK_DEMO
            const int height=570;
#else
            const int height=715;
#endif
            var desired=SizeFromClientSize(new Size((int)Math.Round(480*DeviceDpi/96.0),(int)Math.Round(height*DeviceDpi/96.0)));
            Size=new Size(Math.Min(desired.Width,Math.Max(1,area.Width-16)),Math.Min(desired.Height,Math.Max(1,area.Height-16)));
            MinimumSize=MaximumSize=Size;
            CenterToScreen();
            ActiveControl=secret;
        };
        FormClosing+=(_,e)=>{
            if(DialogResult!=DialogResult.OK)return;
            var invalid=Username.Length==0?name:string.IsNullOrWhiteSpace(Password)?secret:null;
            if(invalid==null)return;
            e.Cancel=true;
            DialogResult=DialogResult.None;
            invalid.Focus();
            UiLanguage.Message(this,"Vyplňte povinné pole: "+invalid.AccessibleName?.TrimEnd(' ','*'));
        };
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if(keyData!=Keys.Escape||language.DroppedDown)return base.ProcessDialogKey(keyData);
        DialogResult=DialogResult.Cancel;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if(disposing)heading.Dispose();
    }

    internal static void Verify()
    {
        using var login=new LoginWindow();
#if !VCK_DEMO
        login.AllowMapping();
        login.Connection("SharePoint • test mapping",false);
#endif
        login.Show();
        login.PerformLayout();
#if !VCK_DEMO
        if(!login.mapping.Visible||login.mapping.Height<login.mapping.Font.Height||login.mapping.DialogResult!=DialogResult.Abort)throw new InvalidOperationException("SharePoint mapping button missing or clipped");
#endif
        if(login.FormBorderStyle!=FormBorderStyle.FixedDialog||login.MinimumSize!=login.MaximumSize||login.MaximizeBox)throw new InvalidOperationException("Login window size lock");
        if(!login.secret.UseSystemPasswordChar||login.AcceptButton==null)throw new InvalidOperationException("Login defaults");
        login.secret.Text=" example ";
        login.reveal.Checked=true;
        if(login.secret.UseSystemPasswordChar||login.Password!=" example ")throw new InvalidOperationException("Password visibility");
        login.ResetSecret();
        if(!login.secret.UseSystemPasswordChar||login.Password.Length!=0)throw new InvalidOperationException("Password reset");
    }
}
