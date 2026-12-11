namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    void AddLanguageSettings(TableLayoutPanel stack)
    {
        var card=WorkspaceCard();
        Put(card,Heading("Jazyk aplikácie"));
        Put(card,Note("Zvolený jazyk platí pre celé rozhranie tohto počítača. Údaje meradiel a dokumenty sa neprekladajú."));
        var languages=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        languages.Items.AddRange(["Slovenčina (SK)","English (EN)","Čeština (CZ)"]);
        languages.SelectedIndex=UiLanguage.Current switch{"en"=>1,"cs"=>2,_=>0};
        Put(card,languages);
        Put(card,ActionButton("Uložiť jazyk",()=>{
            if(!testMode)UiLanguage.Save(new[]{"sk","en","cs"}[Math.Max(0,languages.SelectedIndex)]);
            UiLanguage.Message(this,"Jazyk uložený. Zmena sa prejaví po novom spustení aplikácie.","CCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return Task.CompletedTask;
        }));
        Put(stack,card);
    }
}
