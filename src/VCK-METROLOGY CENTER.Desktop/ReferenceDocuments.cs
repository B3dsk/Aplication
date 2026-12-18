#if !VCK_DEMO
using System.Text.Json;
using System.Security.Cryptography;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record ReferenceDocument(string StandardId,string Type,string Number,DateOnly CalibrationDate,
        DateTimeOffset Created,DateTimeOffset RetainUntil,string Actor,string File,string Hash);
    string ReferenceDocumentsFolder=>Path.Combine(Path.GetDirectoryName(SharedStandardsFolder)!,"Documents");
    void ReferenceDocumentPage(TableLayoutPanel stack)
    {
        EnsureTestStandard();
        Put(stack,Heading("Etalóny • protokoly a kalibrácie"));
        Put(stack,Note("Spoločný katalóg a archív. Každý nový dokument sa uchováva najmenej 10 rokov od vloženia. História sa neprepisuje."));
        if(IsAdmin){
            Put(stack,ActionButton("+ Pridať etalón",()=>EditStandard(null)));
            Put(stack,ActionButton("+ Založiť kalibráciu / protokol etalónu",AddReferenceDocument));
        }
        foreach(var standard in Standards().OrderBy(x=>x.Id)){
            var chosen=standard;
            Put(stack,Heading(standard.Display));
            if(IsAdmin)Put(stack,ActionButton("Upraviť "+standard.Id,()=>EditStandard(chosen)));
            var folder=Path.Combine(ReferenceDocumentsFolder,StandardKey(standard.Id));
            if(!Directory.Exists(folder))continue;
            foreach(var path in Directory.EnumerateFiles(folder,"*.json")){
                var record=JsonSerializer.Deserialize<ReferenceDocument>(File.ReadAllBytes(path))??throw new InvalidDataException("Nečitateľný archív etalónu.");
                if(StandardKey(record.StandardId)!=StandardKey(standard.Id)||Path.GetFileName(record.File)!=record.File)throw new InvalidDataException("Neplatná väzba archívu.");
                Put(stack,ActionButton(record.Type+" · "+record.Number+" · "+record.CalibrationDate.ToString("dd.MM.yyyy")+" · uchovať do "+record.RetainUntil.ToString("dd.MM.yyyy"),()=>{
                    var file=Path.Combine(folder,record.File);
                    if(HashFile(file)!=record.Hash)throw new InvalidDataException("Kontrolný súčet dokumentu nesedí.");
                    using var save=new SaveFileDialog{Filter="Dokument (*.*)|*.*",AddExtension=true,FileName="Etalon-"+Path.GetFileName(record.File)};
                    if(save.ShowDialog(this)==DialogResult.OK)File.Copy(file,save.FileName,false);
                    return Task.CompletedTask;
                }));
            }
        }
        Put(stack,ActionButton("Obnoviť katalóg a archív",()=>{Navigate("Etalóny");return Task.CompletedTask;}));
    }
    void EnsureTestStandard()
    {
        if(!IsAdmin)return;
        const string id="TEST-1E-10-15-00001";
        if(Standards().Any(x=>x.Id.Equals(id,StringComparison.OrdinalIgnoreCase)))return;
        SaveSharedStandard(new Standard(id,"blocks","123456789","Ideex","Q123/26/0001",
            new DateOnly(2026,12,1),new DateOnly(2027,11,30),
            "(0,02 - 150) mm, U = (0,08 + 0,001 · L) µm; k = 2; L v mm",
            150,"F.H. P/2026/TEST",currentUser.Name),null);
    }
    Task AddReferenceDocument()
    {
        RequireAdmin();
        var all=Standards();
        if(all.Count==0)throw new InvalidDataException("Najprv pridajte etalón.");
        using var form=new EntryDialog("Dokument etalónu",uiZoom);
        form.Choice("standard","Etalón *",new[]{""}.Concat(all.Select(x=>x.Id)));
        form.Choice("document","Typ *",["Kalibračný certifikát","Kalibračný protokol","Medzikontrola","Fotografia – testovací doklad"]);
        form.TextField("number","Číslo dokumentu *");
        form.TextField("date","Dátum vykonania (dd.MM.rrrr) *");
        if(form.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        var id=form.Value("standard");var number=form.Value("number");
        if(!all.Any(x=>x.Id==id)||number.Length==0||!DateOnly.TryParseExact(form.Value("date"),"d.M.yyyy",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var date)||date>DateOnly.FromDateTime(DateTime.Today))
            throw new InvalidDataException("Skontrolujte etalón, číslo a dátum.");
        using var picker=new OpenFileDialog{Filter="Dokumenty (*.pdf;*.png;*.jpg;*.jpeg)|*.pdf;*.png;*.jpg;*.jpeg",CheckFileExists=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
        var bytes=File.ReadAllBytes(picker.FileName);
        var ext=Path.GetExtension(picker.FileName).ToLowerInvariant();
        if(bytes.Length<5||bytes.Length>20*1024*1024)throw new InvalidDataException("Zvoľte dokument do 20 MiB.");
        if(ext==".pdf"){
            if(System.Text.Encoding.ASCII.GetString(bytes,0,5)!="%PDF-")throw new InvalidDataException("Neplatná PDF hlavička.");
        }else if(ext is ".png" or ".jpg" or ".jpeg"){
            using var stream=new MemoryStream(bytes);
            using var image=Image.FromStream(stream,true,true);
            if(image.Width<1||image.Height<1)throw new InvalidDataException("Neplatný obrázok.");
        }else throw new InvalidDataException("Podporované sú PDF, PNG a JPG.");
        RequireAdmin();
        var folder=Path.Combine(ReferenceDocumentsFolder,StandardKey(id));Directory.CreateDirectory(folder);
        var key=Guid.NewGuid().ToString("N");var now=DateTimeOffset.UtcNow;
        var record=new ReferenceDocument(id,form.Value("document"),number,date,now,now.AddYears(10),currentUser.Name,key+ext,Convert.ToHexString(SHA256.HashData(bytes)));
        WriteImmutable(Path.Combine(folder,record.File),bytes);
        WriteImmutable(Path.Combine(folder,key+".json"),JsonSerializer.SerializeToUtf8Bytes(record));
        Navigate("Etalóny");return Task.CompletedTask;
    }
}
#endif
