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
        public static MailOptions Default=>new(false,"",587,"","","","08:00");
        public string[] Recipients=>To.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        public void Validate(bool connectionRequired)
        {
            if(!TimeOnly.TryParseExact(Time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out _))
                throw new InvalidDataException("Čas musí byť vo formáte HH:mm.");
            if(!connectionRequired&&!Enabled)return;
            if(Port<1||Port>65535||Port==465||Uri.CheckHostName(Host)==UriHostNameType.Unknown)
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
        Put(stack,Note("Denný súhrn po termíne a v nastavenom horizonte. Odosiela sa len počas behu aplikácie. Používajte výhradne firemný SMTP server a oprávnené adresy."));
        var enabled=new CheckBox{Text="Povoliť automatické e-mailové upozornenia",Checked=mailOptions.Enabled,AutoSize=true};
        Put(stack,enabled);
        TextBox Field(string label,string text,bool secret=false)
        {
            Put(stack,new Label{Text=label,AutoSize=true,ForeColor=Ink,Margin=new Padding(0,8,0,4)});
            var input=new TextBox{Text=text,UseSystemPasswordChar=secret,MaxLength=secret?1024:2000};
            Put(stack,input);return input;
        }
        var host=Field("SMTP server",mailOptions.Host);
        var port=Field("SMTP port (STARTTLS)",mailOptions.Port.ToString(CultureInfo.InvariantCulture));
        var from=Field("Od adresy",mailOptions.From);
        var to=Field("Príjemcovia (oddeliť bodkočiarkou)",mailOptions.To);
        var user=Field("SMTP používateľ (nepovinný)",mailOptions.User);
        var pass=Field("SMTP heslo (iba pre aktuálne spustenie)",sessionMailPassword,true);
        var time=Field("Čas denného súhrnu (HH:mm)",mailOptions.Time);
        Put(stack,Note("TLS je povinné. Heslo sa neukladá do súboru ani do databázy. Pre automatické spustenia môže IT nastaviť premennú CCKMC_SMTP_PASSWORD. Port 465 a OAuth2 zatiaľ nie sú podporované."));
        var status=Note("Stav: "+mailStatus);
        Put(stack,status);
        MailOptions ReadOptions(bool requireConnection)
        {
            if(!int.TryParse(port.Text,out int n))throw new InvalidDataException("Neplatný port.");
            var options=new MailOptions(enabled.Checked,host.Text.Trim(),n,from.Text.Trim(),to.Text.Trim(),user.Text.Trim(),time.Text.Trim());
            options.Validate(requireConnection);return options;
        }
        Put(stack,ActionButton("Uložiť e-mailové nastavenia",()=>{
            if(mailWorking)throw new InvalidOperationException("Práve prebieha odosielanie.");
            var options=ReadOptions(false);
            if(!testMode)AtomicText(MailSettingsPath,JsonSerializer.Serialize(options));
            mailOptions=options;sessionMailPassword=pass.Text;
            mailStatus=options.Enabled?"Zapnuté – čaká na denný čas.":"Vypnuté.";
            status.Text="Stav: "+mailStatus;state.Text="E-mailové nastavenia uložené.";
            return Task.CompletedTask;
        }));
        Put(stack,ActionButton("Odoslať skúšobný e-mail",async()=>{
            if(testMode||mailWorking)return;
            var options=ReadOptions(true);
            var password=pass.Text.Length>0?pass.Text:Environment.GetEnvironmentVariable("CCKMC_SMTP_PASSWORD")??"";
            if(UiLanguage.Message(this,"Odoslať skúšobnú správu na: "+string.Join("; ",options.Recipients)+"?","VCK-METROLOGY CENTER",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            mailWorking=true;
            try{
                await SendMail(options,password,UiLanguage.T("VCK-METROLOGY CENTER – test upozornení"),UiLanguage.T("Toto je skúšobná správa bez údajov meradiel."));
                mailStatus="SMTP server prijal skúšobnú správu.";
                if(!status.IsDisposed)status.Text="Stav: "+mailStatus;
            }catch(Exception ex){
                mailStatus="Skúšobné odoslanie zlyhalo ("+ex.GetType().Name+").";
                if(!status.IsDisposed)status.Text="Stav: "+mailStatus;
            }finally{mailWorking=false;}
        }));
    }
    static async Task SendMail(MailOptions options,string password,string subject,string body)
    {
        options.Validate(true);
        if(options.User.Length>0&&password.Length==0)throw new InvalidOperationException("Chýba SMTP heslo.");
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
            await SendMail(options,MailPassword(options),UiLanguage.T("VCK-METROLOGY CENTER – upozornenia na kalibrácie"),body.ToString());
            AtomicText(MailLastPath,today);
            mailStatus="Denný súhrn prijatý SMTP serverom: "+now.ToString("dd.MM.yyyy HH:mm");
        }catch(Exception ex){mailStatus="E-mail sa nepodarilo potvrdiť ("+ex.GetType().Name+").";}
        finally{mailWorking=false;}
    }
    static void VerifyMailSettings()
    {
        MailOptions.Default.Validate(false);
        var example=new MailOptions(true,"smtp.example.test",587,"sender@example.test","recipient@example.test","","08:00");
        example.Validate(true);
        foreach(var invalid in new[]{example with{To="invalid"},example with{Port=465},example with{Time="99:00"},example with{To="a@example.test;a@example.test"}})
        {
            bool rejected=false;try{invalid.Validate(true);}catch(InvalidDataException){rejected=true;}
            if(!rejected)throw new InvalidOperationException("SMTP configuration validation failed.");
        }
        var serialized=JsonSerializer.Serialize(example);
        if(serialized.Contains("Password",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("SMTP secret serialization.");
    }
}
