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
    internal static string Version=>DesktopUpdates.DisplayVersion(typeof(StartupBrand).Assembly.GetName().Version!.ToString(3));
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
    readonly TextBox name=new(){Text="admin",MaxLength=500,BorderStyle=BorderStyle.None};
    readonly TextBox secret=new(){UseSystemPasswordChar=true,MaxLength=256,BorderStyle=BorderStyle.None};
    readonly CheckBox reveal=new(){Text="Zobraziť heslo",AutoSize=true};
    readonly ComboBox language=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Font heading=new("Segoe UI",19,FontStyle.Bold);
    readonly Font body=new("Segoe UI",11,FontStyle.Regular);
    readonly ToolTip pathTip=new();
    static readonly Color BorderColor=Color.FromArgb(218,223,230);
    static readonly Color Muted=Color.FromArgb(86,96,109);
    static readonly Color Accent=Color.FromArgb(25,77,161);
    internal string Username=>name.Text.Trim();
    internal string Password=>secret.Text;
    internal void ResetSecret(){reveal.Checked=false;secret.Clear();ActiveControl=secret;}

#if !VCK_DEMO
    readonly CheckBox remember=new(){Text="Zapamätať spoločný účet na 30 dní",AutoSize=true};
    readonly Label connection=new(){AutoSize=true,MaximumSize=new Size(390,0)};
    readonly Button reconnect=new(){Text="Skúsiť pripojenie znova",AutoSize=true,Visible=false,DialogResult=DialogResult.Retry};
    readonly Button mapping=new(){Text="Vybrať / zmeniť SharePoint priečinok",AutoSize=true,MinimumSize=new Size(0,44),Visible=false,DialogResult=DialogResult.Abort};
    readonly Label mappingState=new(){AutoSize=true,Visible=false,ForeColor=Muted};
    readonly Label libraryName=new(){AutoSize=true,Visible=false,ForeColor=Muted};
    internal void SharedConnection(string path,bool available,bool locked)
    {
        Connection(available?"●  SharePoint – lokálny priečinok dostupný":"●  SharePoint – úložisko nedostupné",false);
        connection.ForeColor=available?Color.FromArgb(19,113,66):Color.FromArgb(157,82,17);
        libraryName.Text=string.IsNullOrWhiteSpace(path)?"":Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        libraryName.Visible=true;pathTip.SetToolTip(libraryName,path);
        mappingState.Text=locked?"Spoločné úložisko uzamknuté":"Prvé mapovanie úložiska";
        mappingState.Visible=true;
        mapping.Text=locked?"Zmeniť mapovanie – správca":"Vybrať SharePoint priečinok";
    }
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
        Text=$"Prihlásenie do VCK-METROLOGY CENTER • v{StartupBrand.Version} • Build {DesktopUpdates.DisplayBuild}";
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Font=body;
        ClientSize=new Size(480,560);
        BackColor=Color.White;
        ForeColor=Color.FromArgb(25,34,48);
        AutoScroll=true;
        AutoSize=false;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        MinimizeBox=false;
        var card=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=0,Margin=Padding.Empty};
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        Controls.Add(card);
        void Row(Control control,int top=0,int inset=28)
        {
            control.Margin=new Padding(inset,top,inset,0);
            control.Dock=DockStyle.Top;
            int row=card.RowCount++;control.TabIndex=row;
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.Controls.Add(control,0,row);
        }
        var banner=StartupBrand.Header(86);banner.MinimumSize=new Size(0,86);
        Row(banner,0,0);
        Row(new Label{Text="Prihlásenie",Font=heading,AutoSize=true},18);
        void Field(string caption,Control control){
            Row(new Label{Text=caption,AutoSize=true,ForeColor=Muted},10);
            if(control is TextBox input){
                var frame=new Panel{Height=44,MinimumSize=new Size(0,44),AutoSize=false,BackColor=Color.White,Padding=new Padding(12,0,12,0)};
                frame.Controls.Add(input);input.Dock=DockStyle.None;input.Anchor=AnchorStyles.None;
                void Place(){
                    var h=input.PreferredHeight;
                    int minimum=h+Math.Max(12,(int)Math.Round(16*frame.DeviceDpi/96.0));
                    if(frame.MinimumSize.Height<minimum)frame.MinimumSize=new Size(0,minimum);
                    input.SetBounds(frame.Padding.Left,Math.Max(2,(frame.ClientSize.Height-h)/2),Math.Max(1,frame.ClientSize.Width-frame.Padding.Horizontal),h);
                    frame.Invalidate();
                }
                frame.SizeChanged+=(_,_)=>Place();input.FontChanged+=(_,_)=>Place();
                input.GotFocus+=(_,_)=>frame.Invalidate();input.LostFocus+=(_,_)=>frame.Invalidate();
                frame.Paint+=(_,e)=>{if(frame.Width<2||frame.Height<2)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var p=RoundRect(frame.ClientRectangle,8*frame.DeviceDpi/96f);using var pen=new Pen(input.Focused?Accent:BorderColor);e.Graphics.DrawPath(pen,p);};
                frame.Click+=(_,_)=>input.Focus();Row(frame,4);Place();
            }else Row(control,4);
        }
        Field("Používateľské meno *",name);
        Field("Heslo *",secret);
        Row(reveal,9);
#if !VCK_DEMO
        Row(remember,6);
        var divider=new Panel{Height=1,MinimumSize=new Size(0,1),BackColor=BorderColor};Row(divider,12);
        Row(connection,12);Row(libraryName,3);Row(mappingState,7);
        Row(reconnect,4);
        StyleButton(mapping,false);Row(mapping,12);
        card.SizeChanged+=(_,_)=>{foreach(var label in new[]{connection,libraryName,mappingState})label.MaximumSize=new Size(Math.Max(100,card.ClientSize.Width-label.Margin.Horizontal),0);};
#endif
        reveal.CheckedChanged+=(_,_)=>secret.UseSystemPasswordChar=!reveal.Checked;
        var submit=new Button{Text="Prihlásiť",DialogResult=DialogResult.OK,AutoSize=true,MinimumSize=new Size(0,44),FlatStyle=FlatStyle.Flat,
            BackColor=Accent,ForeColor=Color.White,UseVisualStyleBackColor=false};
        StyleButton(submit,true);
        Row(submit,16);
        AcceptButton=submit;
        language.Items.AddRange(["Slovenčina (SK)","English (EN)","Čeština (CZ)"]);
        language.SelectedIndex=UiLanguage.Current switch{"en"=>1,"cs"=>2,_=>0};
        Field("Jazyk",language);
        card.Padding=new Padding(0,0,0,22);
        void Translate(){
            UiLanguage.Apply(this);
            name.AccessibleName=UiLanguage.T("Používateľské meno *");
            secret.AccessibleName=UiLanguage.T("Heslo *");
            language.AccessibleName=UiLanguage.T("Jazyk");
        }
        void FitContent()
        {
            if(IsDisposed)return;
            var area=Screen.FromControl(this).WorkingArea;
            MinimumSize=Size.Empty;MaximumSize=Size.Empty;
            int width=(int)Math.Round(480*DeviceDpi/96.0);
            var maxClient=new Size(Math.Max(1,area.Width-(Width-ClientSize.Width)-24),
                Math.Max(1,area.Height-(Height-ClientSize.Height)-24));
            width=Math.Min(width,maxClient.Width);
            ClientSize=new Size(width,Math.Min(ClientSize.Height,maxClient.Height));
            card.PerformLayout();PerformLayout();
            int desiredHeight=Math.Max(card.Height,card.GetPreferredSize(new Size(card.Width,0)).Height);
            ClientSize=new Size(width,Math.Max(1,Math.Min(desiredHeight,maxClient.Height)));
            card.PerformLayout();PerformLayout();
            MinimumSize=MaximumSize=Size;
            CenterToScreen();
        }
        Translate();
        language.SelectedIndexChanged+=(_,_)=>{
            if(language.SelectedIndex<0)return;
            try{UiLanguage.Change(new[]{"sk","en","cs"}[language.SelectedIndex]);Translate();if(Visible)FitContent();}
            catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        };
        Load+=(_,_)=>{FitContent();ActiveControl=secret;};
        Shown+=(_,_)=>{FitContent();ActiveControl=secret;};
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

    static GraphicsPath RoundRect(Rectangle rect,float radius)
    {
        var p=new GraphicsPath();float x=1,y=1,w=Math.Max(1,rect.Width-3),h=Math.Max(1,rect.Height-3),d=Math.Min(radius*2,Math.Min(w,h));
        p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
    }
    static void StyleButton(Button button,bool primary)
    {
        button.FlatStyle=FlatStyle.Flat;button.UseVisualStyleBackColor=false;button.BackColor=primary?Accent:Color.White;
        button.ForeColor=primary?Color.White:Color.FromArgb(25,34,48);button.FlatAppearance.BorderSize=0;
        button.MinimumSize=new Size(0,44);
        if(!primary)button.Paint+=(_,e)=>{if(button.Width<4||button.Height<4)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var p=RoundRect(Rectangle.Inflate(button.ClientRectangle,-1,-1),8*button.DeviceDpi/96f);using var pen=new Pen(BorderColor);e.Graphics.DrawPath(pen,p);};
        button.FlatAppearance.BorderColor=BorderColor;button.FlatAppearance.MouseOverBackColor=primary?StartupBrand.Ink:Color.FromArgb(240,244,249);
        button.Cursor=Cursors.Hand;
        void Shape(){if(button.Width<2||button.Height<2)return;using var p=RoundRect(button.ClientRectangle,8*button.DeviceDpi/96f);var old=button.Region;button.Region=new Region(p);old?.Dispose();}
        button.SizeChanged+=(_,_)=>Shape();Shape();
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
        if(disposing){heading.Dispose();body.Dispose();pathTip.Dispose();}
    }

    internal static void Verify()
    {
        using var login=new LoginWindow();
#if !VCK_DEMO
        login.AllowMapping();
        login.SharedConnection(@"C:\Demo\VCK-MC",true,true);
#endif
        login.Show();
        login.PerformLayout();
#if !VCK_DEMO
        if(!login.mappingState.Visible||login.libraryName.Text!="VCK-MC"||!login.mapping.Visible||login.mapping.Height<login.mapping.Font.Height||login.mapping.DialogResult!=DialogResult.Abort)throw new InvalidOperationException("SharePoint mapping button missing or clipped");
#endif
        if(login.FormBorderStyle!=FormBorderStyle.FixedDialog||login.MinimumSize!=login.MaximumSize||login.MaximizeBox)throw new InvalidOperationException("Login window size lock");
        foreach(var field in new[]{login.name,login.secret}){
            if(field.Parent==null||field.Parent.Height<field.Height+8||field.Top<4||field.Bottom>field.Parent.Height-4)throw new InvalidOperationException("Login field frame clipped");
        }
        var layout=(TableLayoutPanel)login.Controls[0];
        if(login.ClientSize.Height-layout.Height>Math.Max(12,login.DeviceDpi/4))throw new InvalidOperationException("Unused login window space");
        if(!login.secret.UseSystemPasswordChar||login.AcceptButton==null)throw new InvalidOperationException("Login defaults");
        login.secret.Text=" example ";
        login.reveal.Checked=true;
        if(login.secret.UseSystemPasswordChar||login.Password!=" example ")throw new InvalidOperationException("Password visibility");
        login.ResetSecret();
        if(!login.secret.UseSystemPasswordChar||login.Password.Length!=0)throw new InvalidOperationException("Password reset");
    }
}
