#if !VCK_DEMO
using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    Task ShowArchive()
    {
        RequireAdmin();
        var shared=RequireSyncFolder();
        var archive=Path.Combine(shared,"Archive","Database");
        Directory.CreateDirectory(archive);
        using var form=new Form{Text="Archív databáz • uchovanie 10 rokov",Width=1000,Height=600,StartPosition=FormStartPosition.CenterParent};
        var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true};
        var files=Directory.EnumerateFiles(archive,"*.db.json",SearchOption.AllDirectories)
            .Concat(Directory.Exists(Path.Combine(shared,"Archive","Files"))?Directory.EnumerateFiles(Path.Combine(shared,"Archive","Files"),"*.json",SearchOption.AllDirectories):[]).OrderDescending().ToArray();
        foreach(var file in files){
            using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
            list.Items.Add(doc.RootElement.GetProperty("Created").GetDateTimeOffset().ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss")+" · uchovať do "+doc.RootElement.GetProperty("RetainUntil").GetDateTimeOffset().ToString("dd.MM.yyyy")+" · "+(doc.RootElement.TryGetProperty("Original",out var original)?original.GetString():Path.GetFileName(file)));
        }
        var export=new Button{Text="Overiť a exportovať vybranú archívnu položku",Dock=DockStyle.Bottom,Height=45};
        export.Click+=(_,_)=>{
            try{
                if(list.SelectedIndex<0)throw new InvalidDataException("Vyberte archívnu kópiu.");
                var manifest=files[list.SelectedIndex];using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest));
                bool database=manifest.EndsWith(".db.json",StringComparison.OrdinalIgnoreCase);
                var db=database?manifest[..^5]:Path.ChangeExtension(manifest,".data");
                if(HashFile(db)!=doc.RootElement.GetProperty("Sha256").GetString())throw new InvalidDataException("Kontrolný súčet archívu nesedí.");
                if(database)CheckDatabaseCopy(db);
                var originalName=database?Path.GetFileName(db):Path.GetFileName(doc.RootElement.GetProperty("Original").GetString());
                using var save=new SaveFileDialog{Filter=database?"SQLite (*.db)|*.db":"Všetky súbory (*.*)|*.*",AddExtension=true,FileName=originalName};
                if(save.ShowDialog(form)==DialogResult.OK)File.Copy(db,save.FileName,false);
            }catch(Exception ex){UiLanguage.Message(form,ex.Message);}
        };
        var note=new Label{Dock=DockStyle.Top,AutoSize=true,Text="Archív zachováva SQLite evidenciu, históriu a zabudované prílohy. PDF etalónov sú v Etalony/Documents.\nMazanie archívu aplikácia neposkytuje. Retenciu SharePointu musí nastaviť IT."};
        form.Controls.Add(list);form.Controls.Add(export);form.Controls.Add(note);form.ShowDialog(this);
        return Task.CompletedTask;
    }
}
#endif
