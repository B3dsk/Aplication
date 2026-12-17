using System.Data;
using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record MailOptions(bool Enabled,string Host,int Port,string From,string To,string User,string Time)
    {
        public bool Classic {get;init;}
        public string SmtpFrom {get;init;}="";
        public static MailOptions Default=>new(false,"",587,"","","","08:00");
        public string[] Recipients=>To.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        public void Validate(bool connectionRequired)
        {
            if(!TimeOnly.TryParseExact(Time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))
                throw new InvalidDataException("Čas musí byť vo formáte HH:mm.");
            if(!connectionRequired&&!Enabled)return;
            if(!Classic&&(Port<1||Port>65535||Port==465||Uri.CheckHostName(Host)==UriHostNameType.Unknown))
                throw new InvalidDataException("Zadajte SMTP server a port STARTTLS (zvyčajne 587; port 465 nie je podporovaný).");
            CheckAddress(From);
            if(Recipients.Length is <1 or >20)throw new InvalidDataException("Zadajte 1 až 20 oprávnených príjemcov.");
            foreach(var address in Recipients)CheckAddress(address);
            if(Recipients.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Recipients.Length)
                throw new InvalidDataException("Duplicitná e-mailová adresa.");
        }
        static void CheckAddress(string value)
        {
            if(!MailAddress.TryCreate(value,out var address)||!string.Equals(address.Address,value,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Neplatná e-mailová adresa.");
        }
    }
    readonly System.Windows.Forms.Timer mailTimer=new(){Interval=60000};
    MailOptions mailOptions=MailOptions.Default;
    string sessionMailPassword="";
    bool mailWorking;
    DateTimeOffset nextMailAttempt=DateTimeOffset.MinValue;
    string mailStatus="Bez odoslania";
    string MailSettingsPath=>Path.Combine(root,"email-settings.json");
    string MailLastPath=>Path.Combine(root,"email-last-success.txt");
    string MailPassword(MailOptions options)=>options.User.Length==0?"":sessionMailPassword.Length>0?sessionMailPassword:Environment.GetEnvironmentVariable("CCKMC_SMTP_PASSWORD")??"";
    void LoadMailSettings()
    {
        try{
            if(File.Exists(MailSettingsPath)){
                var saved=JsonSerializer.Deserialize<MailOptions>(File.ReadAllText(MailSettingsPath))??throw new InvalidDataException();
                saved.Validate(saved.Enabled);mailOptions=saved;
            }
        }catch{mailOptions=MailOptions.Default;mailStatus="Konfigurácia neplatná – odosielanie vypnuté.";}
    }
    static void AtomicText(string path,string content)
    {
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,content);File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    void AddMailSettings(TableLayoutPanel stack)
    {
        Put(stack,Heading("E-mailové upozornenia"));
        Put(stack,Note("Denný súhrn po termíne a v nastavenom horizonte. Odosiela sa len počas behu aplikácie. Používajte iba schválené firemné účty a adresy."));
        var enabled=new CheckBox{Text="Povoliť automatické e-mailové upozornenia",Checked=mailOptions.Enabled,AutoSize=true};
        Put(stack,enabled);
        TextBox Field(string label,string text,bool secret=false)
        {
            Put(stack,new Label{Text=label,AutoSize=true,ForeColor=Ink,Margin=new Padding(0,8,0,4)});
            var input=new TextBox{Text=text,UseSystemPasswordChar=secret,MaxLength=secret?1024:2000};
            Put(stack,input);return input;
        }
        var classic=new CheckBox{Text="Použiť Outlook Classic (COM) namiesto SMTP",Checked=mailOptions.Classic,AutoSize=true};
        Put(stack,classic);
        var account=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        if(mailOptions.Classic){account.Items.Add(mailOptions.From);account.SelectedIndex=0;}
        var hint=Note("Otvorte klasický Outlook, načítajte účty a vyberte odosielateľa. Heslo sa nezadáva. Outlook môže žiadať potvrdenie.");
        Put(stack,hint);
        var load=ActionButton("Načítať účty Outlooku",async()=>{
            if(mailWorking||testMode)return;
            mailWorking=true;
            hint.Text="Načítavam účty. Skontrolujte prípadnú výzvu Outlooku.";
            try{
                var addresses=await ClassicOutlook();
                if(account.IsDisposed)return;
                account.Items.Clear();
                account.Items.AddRange(addresses);
                account.SelectedIndex=addresses.Length==1?0:Array.FindIndex(addresses,a=>a.Equals(mailOptions.From,StringComparison.OrdinalIgnoreCase));
                hint.Text="Načítané účty: "+addresses.Length+". Skontrolujte odosielateľa pred uložením.";
            }catch(Exception){
                if(!account.IsDisposed)hint.Text="Načítanie zlyhalo. Otvorte klasický Outlook a skontrolujte prihlásenie.";
                throw;
            }finally{mailWorking=false;}
        });
        Put(stack,load);
        Put(stack,account);
        int start=stack.Controls.Count;
        var host=Field("SMTP server",mailOptions.Host);
        var port=Field("SMTP port (STARTTLS)",mailOptions.Port.ToString(CultureInfo.InvariantCulture));
        var from=Field("Od adresy",mailOptions.Classic?mailOptions.SmtpFrom:mailOptions.From);
        var user=Field("SMTP používateľ (nepovinný)",mailOptions.User);
        var pass=Field("SMTP heslo (iba pre aktuálne spustenie)",sessionMailPassword,true);
        Put(stack,Note("SMTP vyžaduje STARTTLS. Port 465 a OAuth2 nie sú podporované. Heslo sa neukladá."));
        var smtpFields=stack.Controls.Cast<Control>().Skip(start).ToArray();
        void ShowMode(){
            foreach(var field in smtpFields)field.Visible=!classic.Checked;
            hint.Visible=load.Visible=account.Visible=classic.Checked;
        }
        classic.CheckedChanged+=(_,_)=>{enabled.Checked=false;ShowMode();};
        ShowMode();
        var to=Field("Príjemcovia (oddeliť bodkočiarkou)",mailOptions.To);
        var time=Field("Čas denného súhrnu (HH:mm)",mailOptions.Time);
        var status=Note("Stav: "+mailStatus);
        Put(stack,status);
        MailOptions ReadOptions(bool requireConnection)
        {
            if(classic.Checked){
                if(account.SelectedItem is not string sender)throw new InvalidDataException("Načítajte účty Outlooku a vyberte odosielateľa.");
                var outlook=new MailOptions(enabled.Checked,host.Text.Trim(),mailOptions.Port,sender,to.Text.Trim(),user.Text.Trim(),time.Text.Trim()){Classic=true,SmtpFrom=from.Text.Trim()};
                outlook.Validate(true);
                return outlook;
            }
            if(!int.TryParse(port.Text,out int n))throw new InvalidDataException("Neplatný port.");
            var options=new MailOptions(enabled.Checked,host.Text.Trim(),n,from.Text.Trim(),to.Text.Trim(),user.Text.Trim(),time.Text.Trim());
            options.Validate(requireConnection);return options;
        }
        Put(stack,ActionButton("Uložiť e-mailové nastavenia",()=>{
            if(mailWorking)throw new InvalidOperationException("Práve prebieha odosielanie.");
            var options=ReadOptions(false);
            if(!testMode)AtomicText(MailSettingsPath,JsonSerializer.Serialize(options));
            mailOptions=options;sessionMailPassword=options.Classic?"":pass.Text;
            mailStatus=options.Enabled?"Zapnuté – čaká na denný čas.":"Vypnuté.";
            status.Text="Stav: "+mailStatus;state.Text="E-mailové nastavenia uložené.";
            return Task.CompletedTask;
        }));
        var test=new Button{Text="Odoslať skúšobný e-mail",AutoSize=true,Padding=new Padding(14,8,14,8)};
        StyleAction(test);
        Put(stack,test);
        test.Click+=async(_,_)=>{
            const string caption="Skúšobný e-mail";
            void Report(string result,MessageBoxIcon icon)
            {
                if(IsDisposed||Disposing)return;
                if(!status.IsDisposed)status.Text="Stav: "+result;
                UiLanguage.Message(this,result,caption,MessageBoxButtons.OK,icon);
            }
            if(testMode||busy||mailWorking){
                Report(testMode?"Interný testovací režim blokuje odoslanie.":mailWorking?"Práve prebieha odosielanie.":"Aplikácia pracuje. Skúste to po dokončení operácie.",MessageBoxIcon.Information);
                return;
            }
            mailWorking=true;
            test.Enabled=false;
            bool accepted=false;
            try{
                var options=ReadOptions(true);
                var password=options.Classic?"":pass.Text.Length>0?pass.Text:Environment.GetEnvironmentVariable("CCKMC_SMTP_PASSWORD")??"";
                if(!options.Classic&&options.User.Length>0&&password.Length==0)throw new InvalidDataException("Chýba SMTP heslo pre toto spustenie.");
                if(UiLanguage.Message(this,(options.Classic?"Outlook Classic":"SMTP")+" – "+options.From+"\nOdoslať skúšobnú správu na: "+string.Join("; ",options.Recipients)+"?",caption,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes){
                    status.Text="Test zrušený. Správa nebola odoslaná.";
                    return;
                }
                test.Text="Odosielam…";
                mailStatus=options.Classic?"Čakám na Outlook. Skontrolujte prípadnú výzvu.":"Čakám na odpoveď SMTP servera (limit 30 s).";
                status.Text="Stav: "+mailStatus;
                await SendMail(options,password,UiLanguage.T("VCK-METROLOGY CENTER – test upozornení"),UiLanguage.T("Toto je skúšobná správa bez údajov meradiel."));
                accepted=true;
                mailStatus=options.Classic?"Správa bola odovzdaná Outlooku. Doručenie zatiaľ nie je potvrdené.":"SMTP server prijal skúšobnú správu. Doručenie do schránky zatiaľ nie je potvrdené.";
            }catch(InvalidDataException ex){mailStatus=ex.Message;}
            catch(Exception ex){mailStatus=MailFailure(ex);}
            finally{
                mailWorking=false;
                if(!test.IsDisposed){test.Enabled=true;test.Text=UiLanguage.T("Odoslať skúšobný e-mail");}
            }
            Report(mailStatus,accepted?MessageBoxIcon.Information:MessageBoxIcon.Warning);
        };
    }
    static string MailFailure(Exception error)
    {
        // Never echo raw SMTP replies, account names or credentials.
        for(Exception? e=error;e!=null;e=e.InnerException){
            if(e is OperationCanceledException or TimeoutException)return "Časový limit uplynul. Odoslanie nie je potvrdené. Pred opakovaním skontrolujte schránku.";
            if(e is System.Security.Authentication.AuthenticationException)return "Nepodarilo sa overiť TLS spojenie. Skontrolujte server a certifikát s IT.";
            if(e is System.Net.Sockets.SocketException)return "Chyba sieťového spojenia. Skontrolujte SMTP server a port STARTTLS.";
        }
        if(error is SmtpFailedRecipientException)return "Server odmietol aspoň jedného príjemcu. Ostatní mohli správu dostať.";
        if(error is SmtpException smtp){
            var code=System.Text.RegularExpressions.Regex.Match(smtp.Message,@"\b[245]\.\d{1,3}\.\d{1,3}\b").Value;
            var number=(int)smtp.StatusCode;
            var label=number>0?"SMTP "+number:"SMTP";
            if(code.Length>0)label+=" ("+code+")";
            if(number is 530 or 535||code.StartsWith("5.7."))
                return label+" – Skontrolujte prihlásenie a oprávnenie odosielať. IT môže overiť SMTP AUTH a požiadavku OAuth.";
            return label+" – Odoslanie nie je potvrdené. Skontrolujte server, port STARTTLS a oprávnenia.";
        }
        return "Odoslanie nie je potvrdené ("+error.GetType().Name+").";
    }
    static async Task SendMail(MailOptions options,string password,string subject,string body)
    {
        options.Validate(true);
        if(!options.Classic&&options.User.Length>0&&password.Length==0)throw new InvalidOperationException("Chýba SMTP heslo.");
        if(options.Classic){await ClassicOutlook(options,subject,body);return;}
        using var message=new MailMessage{From=new MailAddress(options.From),Subject=subject,Body=body,IsBodyHtml=false,BodyEncoding=Encoding.UTF8,SubjectEncoding=Encoding.UTF8};
        foreach(var to in options.Recipients)message.To.Add(new MailAddress(to));
        using var client=new SmtpClient(options.Host,options.Port){EnableSsl=true,UseDefaultCredentials=false,DeliveryMethod=SmtpDeliveryMethod.Network};
        if(options.User.Length>0)client.Credentials=new NetworkCredential(options.User,password);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await client.SendMailAsync(message,timeout.Token);
    }
    void StartMailTimer()
    {
        mailTimer.Tick+=async(s,e)=>await CheckMail();
        mailTimer.Start();
    }
    async Task CheckMail()
    {
        if(!IsAdmin||testMode||busy||mailWorking||!mailOptions.Enabled||!File.Exists(Database)||DateTimeOffset.Now<nextMailAttempt)return;
        var options=mailOptions;
        var now=DateTime.Now;
        if(!TimeOnly.TryParseExact(options.Time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var time)||TimeOnly.FromDateTime(now)<time)return;
        string today=now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        mailWorking=true;
        nextMailAttempt=DateTimeOffset.Now.AddMinutes(15);
        try{
            if(File.Exists(MailLastPath)&&File.ReadAllText(MailLastPath).Trim()==today)return;
            using var terms=Terms();
            using var alerts=AlertData(terms,DateOnly.FromDateTime(now),alertWeeks);
            var due=OrderedAlerts(alerts).Where(r=>!r.IsNull("Zostáva dní")).ToArray();
            if(due.Length==0){mailStatus="Žiadne termínové upozornenia na odoslanie.";return;}
            var overdue=due.Count(r=>r.Field<int>("Zostáva dní")<0);
            var body=new StringBuilder(UiLanguage.T("VCK-METROLOGY CENTER – denný súhrn kalibrácií\r\n"));
            body.AppendLine(UiLanguage.T("Dátum: "+today)).AppendLine(UiLanguage.T("Po termíne: "+overdue)).AppendLine("Končí do "+alertWeeks+" týž.: "+(due.Length-overdue));
            foreach(var r in due)body.AppendLine(r.Field<string>("ID")+" | "+r.Field<DateTime>("Nasledujúca kalibrácia").ToString("dd.MM.yyyy")+" | "+UiLanguage.T(r.Field<string>("Detail termínu")??""));
            body.AppendLine(UiLanguage.T("Podrobnosti sú dostupné v aplikácii. Bez certifikátov a príloh."));
            await SendMail(options,options.Classic?"":MailPassword(options),UiLanguage.T("VCK-METROLOGY CENTER – upozornenia na kalibrácie"),body.ToString());
            AtomicText(MailLastPath,today);
            mailStatus=(options.Classic?"Denný súhrn odovzdaný Outlooku: ":"Denný súhrn prijatý SMTP serverom: ")+now.ToString("dd.MM.yyyy HH:mm");
        }catch(Exception ex){mailStatus="E-mail sa nepodarilo potvrdiť ("+ex.GetType().Name+").";}
        finally{mailWorking=false;}
    }
    static void VerifyMailSettings()
    {
        MailOptions.Default.Validate(false);
        var failure=MailFailure(new SmtpException((SmtpStatusCode)535,"5.7.139 private@example.test"));
        if(!failure.Contains("5.7.139")||failure.Contains("private")||!MailFailure(new OperationCanceledException()).Contains("limit"))
            throw new InvalidOperationException("SMTP diagnostic regression");
        var example=new MailOptions(true,"smtp.example.test",587,"sender@example.test","recipient@example.test","","08:00");
        example.Validate(true);
        var classic=example with{Classic=true,Host="",Port=465};
        classic.Validate(true);
        if(JsonSerializer.Deserialize<MailOptions>(JsonSerializer.Serialize(classic))!=classic||
           OutlookAccount(["other@example.test","SENDER@example.test"],classic.From)!=1)
            throw new InvalidOperationException("Outlook identity regression");
        foreach(var accounts in new List<string>[] {new(),new(){classic.From,classic.From}}){
            try{OutlookAccount(accounts,classic.From);}
            catch(InvalidDataException){continue;}
            throw new InvalidOperationException("Outlook sender fallback");
        }
        foreach(var invalid in new[]{example with{To="invalid"},example with{Port=465},example with{Time="99:00"},example with{To="a@example.test;a@example.test"}})
        {
            bool rejected=false;try{invalid.Validate(true);}catch(InvalidDataException){rejected=true;}
            if(!rejected)throw new InvalidOperationException("SMTP configuration validation failed.");
        }
        var serialized=JsonSerializer.Serialize(example);
        if(serialized.Contains("Password",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("SMTP secret serialization.");
    }
}
