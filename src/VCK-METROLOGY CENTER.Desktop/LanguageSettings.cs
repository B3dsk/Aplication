namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    void AddLanguageSettings(TableLayoutPanel stack)
    {
        var card=WorkspaceCard();
        Put(card,Heading("Jazyk aplikácie"));
        Put(card,Note("Zvolený jazyk platí pre celé rozhranie tohto počítača. Údaje meradiel a dokumenty sa neprekladajú."));
        Put(card,Note("Jazyk sa mení okamžite a ukladá automaticky."));
        var languages=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        languages.Items.AddRange(["Slovenčina (SK)","English (EN)","Čeština (CZ)"]);
        languages.SelectedIndex=UiLanguage.Current switch{"en"=>1,"cs"=>2,_=>0};
        languages.SelectedIndexChanged+=(s,e)=>{
            if(busy||languages.SelectedIndex<0)return;
            var code=new[]{"sk","en","cs"}[languages.SelectedIndex];
            if(code==UiLanguage.Current)return;
            try{
                if(!testMode)UiLanguage.SaveAccount(currentUser.Name,code);
                UiLanguage.Change(code,false);
                BeginInvoke(new Action(()=>{
                    if(IsDisposed)return;
                    subtitle.Text=SessionSubtitle();
                    UiLanguage.Apply(this);
                    Navigate("Nastavenia");
                    ApplyZoom(uiZoom);
                    state.Text="Jazyk uložený.";
                }));
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        };
        Put(card,languages);Put(stack,card);
    }
#if VCK_DEMO
    string SessionSubtitle()=>"v"+StartupBrand.Version+" DEMO • "+currentUser.Name+" • "+UiLanguage.T(RoleName(CurrentRole));
#else
    string SessionSubtitle()=>"v"+StartupBrand.Version+" DEV • Build "+DesktopUpdates.DisplayBuild+" • "+currentUser.Name+" • "+UiLanguage.T(RoleName(CurrentRole));
#endif
}
