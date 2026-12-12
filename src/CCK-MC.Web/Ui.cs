using System.Text;
using System.Text.Encodings.Web;
using CckMc;
public static class Ui
{
    public static string E(object? value)=>HtmlEncoder.Default.Encode(value?.ToString()??"");
    static string Token(string token)=>"<input type='hidden' name='__RequestVerificationToken' value='"+E(token)+"'>";
    public static IResult Page(string title,string body)=>Results.Content("""
<!doctype html><html lang="sk"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>VCK-METROLOGY CENTER</title><style>
*{box-sizing:border-box}body{margin:0;background:#f2f5f8;color:#183148;font:15px system-ui,sans-serif}header{background:#183b56;color:white;padding:22px 4vw}header small{color:#c8dce8}main{max-width:1450px;margin:auto;padding:28px 4vw}h1{font-size:26px;margin:0 0 20px}a{color:#176080}button,.action{background:#176080;border:0;border-radius:6px;color:white;padding:10px 16px;text-decoration:none;cursor:pointer;font:inherit;display:inline-block}section{background:white;border:1px solid #dce5ed;border-radius:10px;padding:20px;margin:16px 0}.scroll{overflow:auto}table{border-collapse:collapse;width:100%;font-size:14px}th,td{text-align:left;padding:11px;border-bottom:1px solid #dde5ec;white-space:nowrap}th{background:#e8eff4}input,select{padding:10px;border:1px solid #aebdcb;border-radius:6px;width:100%;font:inherit;background:white}label{display:block;color:#34495e;font-weight:600}.fields{display:grid;grid-template-columns:repeat(auto-fit,minmax(230px,1fr));gap:15px}.bar{display:flex;gap:12px;align-items:center;flex-wrap:wrap}.bar input,.bar select{width:auto}.muted{color:#576c7b}.error,.overdue{color:#a22621}.due30{color:#925300}.due60{color:#655c00}.login{max-width:420px;margin:35px auto}.login label{margin:15px 0}.tag{background:#e8eff4;border-radius:4px;padding:3px 6px}
</style></head><body><header><strong>VCK-METROLOGY CENTER</strong> <small>VCK-METROLOGY CENTER · v0.2.0 DEV</small></header><main>
"""+ "<h1>"+E(title)+"</h1>"+body+"</main></body></html>","text/html; charset=utf-8");
    public static string Login(string token)=>"<section class='login'><form method='post'>"+Token(token)+"<label>Účet<input name='name' autocomplete='username' required></label><label>Heslo<input name='password' type='password' autocomplete='current-password' required></label><button>Prihlásiť</button></form></section>";
    static string State(string s)=>s switch{"valid"=>"Platné","invalid"=>"Neplatné","restricted"=>"Obmedzené použitie","failed"=>"Nevyhovujúce","in_calibration"=>"V kalibrácii","retired"=>"Vyradené",_=>"Neoverené"};
    static string Due(Instrument i)=>CckMc.Program.DueState(i.Due,DateOnly.FromDateTime(DateTime.Today));
    static string DueText(string s)=>s switch{"overdue"=>"Po termíne","due30"=>"Do 30 dní","due60"=>"Do 60 dní","in_date"=>"V termíne",_=>"Neurčené"};
    public static string Dashboard(Account a,List<Instrument> rows,string token,MirrorState mirror,List<string> departments)
    {
        var b=new StringBuilder("<div class='bar'><span>"+E(a.Name)+" · "+E(a.Role)+"</span><form method='post' action='/logout'>"+Token(token)+"<button>Odhlásiť</button></form></div>");
        if(a.CanWrite){var sync=mirror.Read();b.Append("<section><strong>Excel Sync Center</strong><p>"+E(sync.Status)+" · "+E(sync.Success?.ToString("dd.MM.yyyy HH:mm:ss")??"bez exportu")+"</p><a class='action' href='/excel'>Stiahnuť posledný Excel</a> <a class='action' href='/new'>Nové meradlo</a></section>");}
        b.Append("<section><div class='bar'><strong>Zobrazené: "+rows.Count+"</strong><span>Po termíne: "+rows.Count(i=>Due(i)=="overdue")+"</span><span>Do 30 dní: "+rows.Count(i=>Due(i)=="due30")+"</span><span>31–60 dní: "+rows.Count(i=>Due(i)=="due60")+"</span></div><p class='muted'>Počty z aktuálneho výberu, najviac 1 000 záznamov.</p><form class='bar' method='get'><input name='q' placeholder='ID, názov, sériové číslo'><select name='department'><option value=''>Všetky dostupné oddelenia</option>");
        foreach(var d in departments)b.Append("<option>"+E(d)+"</option>");
        b.Append("</select><button>Vyhľadať</button></form><div class='scroll'><table><thead><tr><th>ID meradla</th><th>Názov</th><th>Oddelenie</th><th>Ďalší termín</th><th>Stav termínu</th><th>Metrologický stav</th></tr></thead><tbody>");
        foreach(var i in rows)b.Append("<tr><td><a href='/instrument/"+i.Id+"'>"+E(i.Asset)+"</a></td><td>"+E(i.Name)+"</td><td>"+E(i.Department)+"</td><td>"+E(i.Due?.ToString("dd.MM.yyyy"))+"</td><td class='"+Due(i)+"'>"+DueText(Due(i))+"</td><td>"+State(i.State)+(i.Review!=0?" · kontrola":"")+"</td></tr>");
        return b.Append("</tbody></table></div></section>").ToString();
    }
    public static string Detail(Account a,Instrument i,List<string[]> history,string token,List<string> departments)
    {
        var b=new StringBuilder("<a href='/'>← Evidencia</a><section><h2>"+E(i.Asset)+" · "+E(i.Name)+"</h2><p>"+State(i.State)+" | "+DueText(Due(i))+" | "+E(i.Due?.ToString("dd.MM.yyyy"))+"</p><div class='fields'>");
        foreach(var (label,v) in new (string,object?)[]{("Výrobca",i.Maker),("Sériové číslo",i.Serial),("Oddelenie",i.Department),("Posledná kalibrácia",i.Last),("Interval",i.Interval),("Merací rozsah",i.Range),("Účel",i.Purpose),("Zodpovedná osoba",i.Owner),("Kategória",i.Category),("Používanie",i.Usage),("Typ kalibrácie",i.Mode),("Linka",i.Line),("Stanica",i.Station)})b.Append("<div><label>"+E(label)+"</label>"+E(v)+"</div>");
        b.Append("</div></section><section><h2>História kalibrácií</h2><div class='scroll'><table><tr><th>Dátum</th><th>Vykonal</th><th>Výsledok</th><th>Certifikát</th></tr>");
        foreach(var h in history){b.Append("<tr>");foreach(var cell in h)b.Append("<td>"+E(cell)+"</td>");b.Append("</tr>");}
        b.Append("</table></div></section>");if(a.CanWrite&&i.State!="retired")b.Append(Edit(i,departments,token));return b.ToString();
    }
    public static string Edit(Instrument? i,List<string> departments,string token)
    {
        var b=new StringBuilder("<section><h2>"+(i==null?"Nové meradlo":"Úprava údajov")+"</h2><p class='muted'>Zmena označí meradlo na manuálne overenie. Kalibrácia a zmena metrologického stavu zatiaľ nie sú dostupné.</p><form method='post' action='/save'>"+Token(token)+"<input type='hidden' name='id' value='"+(i?.Id??0)+"'><input type='hidden' name='revision' value='"+(i?.Revision??0)+"'><div class='fields'>");
        void Field(string key,string label,object? value,bool required=true)=>b.Append("<label>"+E(label)+"<input name='"+key+"' value='"+E(value)+"' maxlength='500' "+(required?"required":"")+"></label>");
        void Select(string key,string label,string? current,IEnumerable<(string Value,string Label)> values)
        {b.Append("<label>"+E(label)+"<select name='"+key+"' required><option value=''>Vyberte</option>");foreach(var (v,l) in values)b.Append("<option value='"+E(v)+"' "+(current==v?"selected":"")+">"+E(l)+"</option>");b.Append("</select></label>");}
        Field("asset","ID meradla",i?.Asset);Field("name","Názov",i?.Name);Field("maker","Výrobca",i?.Maker);Field("serial","Sériové číslo (ak existuje)",i?.Serial,false);
        Select("department","Oddelenie",i?.Department,departments.Select(d=>(d,d)));Field("range","Merací rozsah",i?.Range);Field("purpose","Účel použitia",i?.Purpose);Field("owner","Zodpovedná osoba",i?.Owner);Field("category","Kategória",i?.Category);
        Select("usage","Používanie",i?.Usage,[("active","Aktívne"),("stored","Skladované")]);Select("mode","Typ kalibrácie",i?.Mode,[("internal","Interná"),("external","Externá"),("none","Bez kalibrácie")]);Field("interval","Interval v mesiacoch",i?.Interval,false);Field("line","Linka",i?.Line,false);Field("station","Stanica",i?.Station,false);
        return b.Append("</div><p><button>Uložiť</button></p></form></section>").ToString();
    }
}
