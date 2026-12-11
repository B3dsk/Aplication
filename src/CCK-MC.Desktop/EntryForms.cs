using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    readonly System.Windows.Forms.Timer mirrorTimer=new(){Interval=15000};
    bool mirrorWorking;
    void StartMirrorTimer()
    {
        mirrorTimer.Tick+=async(s,e)=>{
            if(busy||mirrorWorking||!File.Exists(Database))return;
            mirrorWorking=true;
            try{
                if(await Task.Run(()=>LocalRecords.Pending(Database))){
                    await Task.Run(()=>LocalRecords.Sync(Database,Mirror));
                    if(!IsDisposed&&!busy)state.Text="Excelová evidencia aktualizovaná.";
                }
            }catch{if(!IsDisposed&&!busy)state.Text="Excel čaká na synchronizáciu – ďalší pokus automaticky.";}
            finally{mirrorWorking=false;}
        };
        mirrorTimer.Start();
    }
    async Task AfterWrite(Action write)
    {
        await Run(()=>{
            write();
            try{LocalRecords.Sync(Database,Mirror);return "Záznam uložený a Excel aktualizovaný.";}
            catch{return "Záznam uložený. Excel čaká na automatické obnovenie.";}
        });
    }
    sealed class EntryDialog:Form
    {
        readonly TableLayoutPanel fields=new(){Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(20)};
        readonly Dictionary<string,Control> values=new();
        public EntryDialog(string caption,Font font)
        {
            Text=caption;Font=font;AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterParent;Size=new Size(650,730);MinimumSize=new Size(390,350);BackColor=Color.White;
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};scroll.Controls.Add(fields);Controls.Add(scroll);
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=true,Padding=new Padding(12),FlowDirection=FlowDirection.RightToLeft};
            var save=new Button{Text="Uložiť",AutoSize=true,Padding=new Padding(10,6,10,6),DialogResult=DialogResult.OK};
            var cancel=new Button{Text="Zrušiť",AutoSize=true,Padding=new Padding(10,6,10,6),DialogResult=DialogResult.Cancel};
            buttons.Controls.Add(save);buttons.Controls.Add(cancel);Controls.Add(buttons);buttons.BringToFront();AcceptButton=save;CancelButton=cancel;
        }
        void AddField(string key,string label,Control input)
        {
            Put(fields,new Label{Text=label,AutoSize=true,ForeColor=Muted,Margin=new Padding(0,8,0,4)});
            input.Margin=new Padding(0,0,0,6);Put(fields,input);values.Add(key,input);
        }
        public void TextField(string key,string label,string initial="")=>AddField(key,label,new TextBox{Text=initial,MaxLength=500});
        public ComboBox Choice(string key,string label,IEnumerable<string> options,string? initial=null,bool editable=false)
        {
            var c=new ComboBox{DropDownStyle=editable?ComboBoxStyle.DropDown:ComboBoxStyle.DropDownList};
            c.Items.AddRange(options.Cast<object>().ToArray());
            if(initial!=null)c.Text=initial;else if(c.Items.Count>0)c.SelectedIndex=0;
            AddField(key,label,c);return c;
        }
        public void DateField(string key,string label)=>AddField(key,label,new DateTimePicker{Format=DateTimePickerFormat.Short,MaxDate=DateTime.Today,Value=DateTime.Today});
        public void FileField(string key,string label)
        {
            var t=new TextBox{ReadOnly=true};AddField(key,label,t);
            var b=new Button{Text="Vybrať súbor...",AutoSize=true,Padding=new Padding(7)};
            b.Click+=(s,e)=>{using var f=new OpenFileDialog{CheckFileExists=true,Filter="Podporované súbory|*.pdf;*.png;*.jpg;*.jpeg;*.txt;*.xlsx;*.docx"};if(f.ShowDialog(this)==DialogResult.OK)t.Text=f.FileName;};
            Put(fields,b);
        }
        public string Value(string key)=>values[key].Text.Trim();
        public DateOnly Date(string key)=>DateOnly.FromDateTime(((DateTimePicker)values[key]).Value);
        public int? Interval(string key)
        {
            var s=Value(key);if(s=="")return null;
            if(!int.TryParse(s,out var n)||n<1||n>1200)throw new InvalidDataException("Interval musí byť 1 až 1200 mesiacov.");
            return n;
        }
    }
    string[] Assets()
    {
        if(!File.Exists(Database))return [];
        using var data=Query("SELECT asset_id FROM instrument ORDER BY asset_id");
        return data.AsEnumerable().Select(r=>r.Field<string>(0)!).ToArray();
    }
    async Task NewInstrument()
    {
        using var f=new EntryDialog("Nové meradlo",layout.Font);
        string[] departments=[];
        if(File.Exists(Database)){using var data=Query("SELECT name FROM department ORDER BY name");departments=data.AsEnumerable().Select(r=>r.Field<string>(0)!).ToArray();}
        f.TextField("asset","ID meradla / Maximo Asset Number *");
        f.TextField("name","Názov *");f.TextField("maker","Výrobca *");f.TextField("serial","Sériové číslo (ak existuje)");f.TextField("model","Model");
        f.Choice("department","Oddelenie * (možno zadať nové)",departments,editable:true);
        f.TextField("range","Merací rozsah *");f.TextField("purpose","Účel použitia *");f.TextField("owner","Zodpovedná osoba *");f.TextField("category","Kategória *");
        f.Choice("usage","Používanie",["Aktívne","Skladované"]);f.Choice("mode","Typ kalibrácie",["Interná","Externá","Bez kalibrácie"]);
        f.TextField("line","Linka / KC");f.TextField("station","Stanica");f.TextField("interval","Kalibračný interval (mesiace)");f.TextField("operational","Prevádzková kontrola (mesiace)");f.TextField("intermediate","Medzikalibračná kontrola (mesiace)");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var x=new InstrumentInput(f.Value("asset"),f.Value("name"),f.Value("maker"),f.Value("serial"),f.Value("model"),f.Value("department"),f.Value("range"),f.Value("purpose"),f.Value("owner"),f.Value("category"),f.Value("usage")=="Aktívne"?"active":"stored",f.Value("mode") switch{"Interná"=>"internal","Externá"=>"external",_=>"none"},f.Value("line"),f.Value("station"),f.Interval("interval"),f.Interval("operational"),f.Interval("intermediate"));
        await AfterWrite(()=>LocalRecords.AddInstrument(Database,x));
    }
    async Task NewCalibration(string? asset=null)
    {
        var assets=Assets();if(assets.Length==0)throw new InvalidOperationException("Najprv pridajte meradlo.");
        using var f=new EntryDialog("Nová kalibrácia",layout.Font);
        f.Choice("asset","Meradlo / ID *",assets,asset);f.DateField("date","Dátum kalibrácie *");f.TextField("performer","Vykonal – technik / dodávateľ *");
        f.Choice("mode","Typ kalibrácie",["Interná","Externá"]);f.Choice("result","Výsledok",["Vyhovuje","Vyhovuje s obmedzením","Nevyhovuje"]);
        f.TextField("certificate","Číslo certifikátu *");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var x=new CalibrationInput(f.Value("asset"),f.Date("date"),f.Value("performer"),f.Value("mode")=="Interná"?"internal":"external",f.Value("result"),f.Value("certificate"));
        await AfterWrite(()=>LocalRecords.AddCalibration(Database,x));
    }
    async Task UploadAttachment(string? asset=null)
    {
        var assets=Assets();if(assets.Length==0)throw new InvalidOperationException("Najprv pridajte meradlo.");
        using var f=new EntryDialog("Nahrať certifikát alebo prílohu",layout.Font);
        var selected=f.Choice("asset","Meradlo / ID *",assets,asset);
        var cal=f.Choice("cal","Priradiť ku kalibrácii",["Bez konkrétnej kalibrácie"]);
        var ids=new Dictionary<string,long>();
        void Reload()
        {
            ids.Clear();cal.Items.Clear();cal.Items.Add("Bez konkrétnej kalibrácie");
            using var data=Query("SELECT c.id,c.calibration_date,coalesce(c.certificate_number,'') AS cert FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$asset ORDER BY c.calibration_date DESC,c.id DESC",selected.Text);
            foreach(DataRow r in data.Rows){var id=Convert.ToInt64(r[0]);var display=$"{r[1]} | {r[2]} | #{id}";ids[display]=id;cal.Items.Add(display);}
            cal.SelectedIndex=0;
        }
        selected.SelectedIndexChanged+=(s,e)=>Reload();Reload();
        f.Choice("kind","Typ súboru",["Kalibračný certifikát (PDF)","Iná príloha"]);f.TextField("description","Popis / poznámka");f.FileField("file","Súbor * (max. 20 MB)");
        if(f.ShowDialog(this)!=DialogResult.OK)return;
        var a=f.Value("asset");long? c=ids.TryGetValue(f.Value("cal"),out var id)?id:null;
        var kind=f.Value("kind")=="Kalibračný certifikát (PDF)"?"certificate":"attachment";var desc=f.Value("description");var path=f.Value("file");
        await AfterWrite(()=>LocalRecords.Attach(Database,a,c,kind,desc,path));
    }
    void CertificatePage(TableLayoutPanel stack)
    {
        Put(stack,ActionButton("+ Nahrať certifikát / prílohu",()=>UploadAttachment()));
        Put(stack,Note("Dokumenty sú uložené v lokálnej databáze pri konkrétnom meradle. Otváranie: vyberte záznam a uložte kópiu."));
        if(testMode||!File.Exists(Database))return;
        LocalRecords.Ensure(Database);
        var data=Query("SELECT a.id AS 'Interné ID',i.asset_id AS 'ID meradla',i.name AS 'Meradlo',a.filename AS 'Súbor',a.kind AS 'Typ',c.certificate_number AS 'Číslo certifikátu',a.description AS 'Popis',a.uploaded_at AS 'Nahrané UTC',a.actor AS 'Používateľ' FROM local_attachment a JOIN instrument i ON i.id=a.instrument_id LEFT JOIN calibration c ON c.id=a.calibration_id ORDER BY a.id DESC");
        var list=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};var choices=new Dictionary<string,long>();
        foreach(DataRow r in data.Rows){var k=$"{r["ID meradla"]} | {r["Súbor"]} | #{r[0]}";choices[k]=Convert.ToInt64(r[0]);list.Items.Add(k);}
        if(list.Items.Count>0)list.SelectedIndex=0;
        Put(stack,list);
        Put(stack,ActionButton("Uložiť kópiu vybraného súboru",()=>{
            if(!choices.TryGetValue(list.Text,out var id))throw new InvalidOperationException("Vyberte prílohu.");
            var file=LocalRecords.ReadAttachment(Database,id);
            using var picker=new SaveFileDialog{FileName=file.Name,Filter="Pôvodný typ súboru|*"+Path.GetExtension(file.Name),OverwritePrompt=true,AddExtension=true};
            if(picker.ShowDialog(this)==DialogResult.OK){
                if(!Path.GetExtension(picker.FileName).Equals(Path.GetExtension(file.Name),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Prípona musí zostať zachovaná.");
                File.WriteAllBytes(picker.FileName,file.Bytes);
            }
            return Task.CompletedTask;
        }));
        AddReadGrid(stack,data);
        Put(stack,Note("Kalibračné záznamy s evidovaným číslom certifikátu (aj bez nahratého súboru):"));
        AddReadGrid(stack,Query("SELECT i.asset_id AS 'ID',c.calibration_date AS 'Dátum',c.certificate_number AS 'Číslo certifikátu' FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE coalesce(c.certificate_number,'')<>'' ORDER BY c.calibration_date DESC"));
    }
}
