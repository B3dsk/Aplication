using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    Task ReviewLocalAccounts(){
        RequireAdmin();
        var users=Accounts.List(currentUser.Name);
        var choice=MessageBox.Show(this,"Áno – exportovať mená, roly, oddelenia a stav bez hesiel.\nNie – porovnať s exportom z iného počítača. Žiadny účet sa nezmení.",
            "Kontrola účtov",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
        if(choice==DialogResult.Yes){
            using var save=new SaveFileDialog{FileName="VCK-ucty.json",Filter="JSON|*.json"};
            if(save.ShowDialog(this)==DialogResult.OK)File.WriteAllText(save.FileName,JsonSerializer.Serialize(users));
        }else if(choice==DialogResult.No){
            using var picker=new OpenFileDialog{Filter="JSON|*.json"};
            if(picker.ShowDialog(this)!=DialogResult.OK)return Task.CompletedTask;
            if(new FileInfo(picker.FileName).Length>4194304)throw new InvalidDataException("Príliš veľký export.");
            var other=JsonSerializer.Deserialize<AppUser[]>(File.ReadAllText(picker.FileName))??throw new InvalidDataException();
            var rows=AccountMigration.Compare([("Tento PC",users),("Export",other)]);
            using var view=new Form{Text="Porovnanie – skontrolujte zhodné mená, oddelenia a administrátorov",Size=new Size(880,500),StartPosition=FormStartPosition.CenterParent};
            view.Controls.Add(new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                DataSource=rows.Select(r=>new{Meno=r.Name,Rola=RoleName(r.Role),Oddelenie=r.Department,Aktívny=r.Active,Zdroj=r.Source,Skontrolovať=r.Conflict}).ToArray()});
            view.ShowDialog(this);
        }
        return Task.CompletedTask;
    }
}
