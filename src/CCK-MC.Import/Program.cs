using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;

namespace CckMc;
public static class Program
{
    static readonly CultureInfo Sk = CultureInfo.GetCultureInfo("sk-SK");
    static readonly string[] Instruments = ["Poradové číslo","ID meradla","Typ meradla","Výrobca","Model","Sériové číslo","Vlastník / útvar","Dátum kalibrácie","Interval (mesiace)","Dátum ďalšej kalibrácie","Stav termínu","Výsledok kalibrácie","Číslo certifikátu","Kalibračná nálepka","Druh / označenie nálepky","Poznámka","Line","Station","Tool ID"];
    static readonly string[] Receipts = ["Č. príjmu","Dátum prijatia","Vlastník / útvar","Odovzdal (meno)","Názov meradla","Počet meradiel","Výrobca / typ","Evidenčné / asset ID","Požadovaný úkon","Stav pri prijatí","Popis poškodenia / poznámka k stavu","Termín kalibrácie podľa štítku","Prijaté po termíne","Prevzal (meno)","Stav","Dátum vydania","Prevzal späť (meno)","Dní v dielni","Poznámka"];
    public static int Main(string[] args)
    {
        try
        {
            if(args is ["self-test"]) { SelfTest(); return 0; }
            if(args is ["excel-mirror",var database,var directory])
            {
                Console.WriteLine(ExcelMirror.Publish(database,directory));
                return 0;
            }
            if(!(args is ["preview",_] || args is ["import",_,_]))
            {
                Console.WriteLine("CCK-MC DEV | preview <workbook.xlsx> | import <workbook.xlsx> <new.db> | excel-mirror <database.db> <dedicated-directory> | self-test");
                return 2;
            }
            var input=new FileInfo(args[1]);
            if(!input.Exists || !input.Extension.Equals(".xlsx",StringComparison.OrdinalIgnoreCase) || input.Length>20_000_000)
                throw new InvalidDataException("Vyžaduje sa XLSX do 20 MB.");
            using(var zip=System.IO.Compression.ZipFile.OpenRead(input.FullName))
                if(zip.Entries.Count>2000 || zip.Entries.Sum(e=>e.Length)>100_000_000)
                    throw new InvalidDataException("XLSX prekračuje limit rozbalených dát.");
            using var book=new XLWorkbook(input.FullName);
            string? target=args[0]=="import"?Path.GetFullPath(args[2]):null;
            if(target!=null && (!target.EndsWith(".db",StringComparison.OrdinalIgnoreCase)||File.Exists(target)))
                throw new InvalidOperationException("Import vyžaduje nový súbor .db; existujúcu databázu neprepíše.");
            using var db=new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
            db.Open();
            var counts=Stage(book,db);
            if(target!=null)
            {
                using(File.Open(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {}
                try
                {
                    using var output=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=target,ForeignKeys=true,Mode=SqliteOpenMode.ReadWrite,Pooling=false}.ToString());
                    output.Open(); db.BackupDatabase(output);
                }
                catch { File.Delete(target); throw; }
            }
            Console.WriteLine(JsonSerializer.Serialize(new{mode=args[0],counts,warning="Vývojové dáta. Všetky meradlá vyžadujú kontrolu povinných údajov."}));
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
    static object Stage(XLWorkbook book,SqliteConnection db)
    {
        Run(db,null,File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"schema.sql")));
        using var tx=db.BeginTransaction();
        int count=0,receipts=0,links=0,history=0;
        var ids=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        var serials=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sheet=book.Worksheet("Evidencia meradiel");
        CheckHeaders(sheet,Instruments);
        foreach(var r in DataRows(sheet))
        {
            var asset=Required(r,2).Normalize().ToUpperInvariant();
            if(ids.ContainsKey(asset)) throw Bad(r,"Duplicitné ID meradla.");
            var serial=Optional(r,6);
            if(serial!=null && new[]{"N/A","NA","-","N.A."}.Contains(serial.ToUpperInvariant())) serial=null;
            if(serial!=null && !serials.Add(serial.Normalize())) throw Bad(r,"Duplicitné sériové číslo.");
            var last=Date(r,8); var interval=Positive(r,9);
            var result=Optional(r,12);
            var state=result?.ToLowerInvariant() switch {
                "nevyhovuje"=>"failed","vyhovuje s obmedzením"=>"restricted",_=>"unreviewed"};
            var dept=Department(db,tx,Required(r,7));
            var id=Insert(db,tx,"instrument",
                ["asset_id","serial","serial_key","name","manufacturer","model","department_id","last_calibration","interval_months","metrological_state","source_result","certificate_number","label_present","label_type","notes","line","station","tool_id","source_row"],
                [asset,serial,serial?.Normalize().ToUpperInvariant(),Required(r,3),Required(r,4),Optional(r,5),dept,last,interval,state,result,Optional(r,13),Optional(r,14),Optional(r,15),Optional(r,16),Optional(r,17),Optional(r,18),Optional(r,19),r.RowNumber()]);
            ids.Add(asset,id); count++;
            if(last!=null)
            {
                Insert(db,tx,"calibration",["instrument_id","calibration_date","result","certificate_number","source"],[id,last,result,Optional(r,13),"excel-import-unverified"]);
                history++;
            }
            Audit(db,tx,"instrument",asset,new{asset,serial,last,interval,state,sourceRow=r.RowNumber()});
        }
        sheet=book.Worksheet("Príjem meradiel");
        CheckHeaders(sheet,Receipts);
        var receiptIds=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var r in DataRows(sheet))
        {
            var number=Required(r,1);
            if(!receiptIds.Add(number)) throw Bad(r,"Duplicitné číslo príjmu.");
            var received=Date(r,2)??throw Bad(r,"Chýba dátum prijatia.");
            var quantity=Positive(r,6)??throw Bad(r,"Chýba počet meradiel.");
            var assets=Required(r,8).Split([',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(a=>a.Normalize()).ToArray();
            if(assets.Length!=quantity||assets.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=quantity)
                throw Bad(r,"Počet meradiel nesúhlasí s počtom jedinečných ID.");
            if(assets.Any(a=>!ids.ContainsKey(a))) throw Bad(r,"Príjem odkazuje na neznáme ID.");
            var released=Date(r,16);
            if(released!=null&&string.CompareOrdinal(released,received)<0) throw Bad(r,"Výdaj pred príjmom.");
            var receipt=Insert(db,tx,"receipt",
                ["receipt_number","received_on","department_id","handed_by","instrument_name","quantity","manufacturer_type","requested_action","intake_condition","damage_notes","label_due_date","received_by","workflow_state","released_on","returned_to","notes","source_row"],
                [number,received,Department(db,tx,Required(r,3)),Optional(r,4),Optional(r,5),quantity,Optional(r,7),Optional(r,9),Optional(r,10),Optional(r,11),Date(r,12),Optional(r,14),Optional(r,15),released,Optional(r,17),Optional(r,19),r.RowNumber()]);
            foreach(var asset in assets)
            { Insert(db,tx,"receipt_instrument",["receipt_id","instrument_id"],[receipt,ids[asset]]); links++; }
            Audit(db,tx,"receipt",number,new{number,assets,received,released,sourceRow=r.RowNumber()});
            receipts++;
        }
        tx.Commit();
        return new{instruments=count,receipts,receiptLinks=links,calibrationHistory=history};
    }
    static IEnumerable<IXLRow> DataRows(IXLWorksheet sheet)
    {
        int last=sheet.LastRowUsed()?.RowNumber()??4;
        if(last>100004) throw new InvalidDataException("Príliš veľa riadkov.");
        for(int i=5;i<=last;i++)
        {
            var row=sheet.Row(i);
            if(Enumerable.Range(1,19).Any(c=>!row.Cell(c).IsEmpty())) yield return row;
        }
    }
    static void CheckHeaders(IXLWorksheet s,string[] expected)
    {
        for(int i=0;i<expected.Length;i++)
            if(s.Cell(4,i+1).GetString().Trim()!=expected[i])
                throw new InvalidDataException($"Hárok {s.Name}, stĺpec {i+1}: neočakávaná hlavička.");
    }
    static string? Optional(IXLRow r,int c)
    {
        var cell=r.Cell(c);
        if(cell.HasFormula) throw Bad(r,$"Vzorec v zdrojovom stĺpci {c} nie je povolený.");
        var value=cell.GetString().Trim();
        if(value.Length>4000) throw Bad(r,$"Príliš dlhá hodnota v stĺpci {c}.");
        return value.Length==0?null:value;
    }
    static string Required(IXLRow r,int c)=>Optional(r,c)??throw Bad(r,$"Chýba údaj v stĺpci {c}.");
    static int? Positive(IXLRow r,int c)
    {
        var value=Optional(r,c);
        if(value==null) return null;
        if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var number)||number<1||number>1200)
            throw Bad(r,$"Neplatné celé kladné číslo v stĺpci {c}.");
        return number;
    }
    static string? Date(IXLRow r,int c)
    {
        var cell=r.Cell(c);
        if(cell.HasFormula) throw Bad(r,$"Vzorec v dátume, stĺpec {c}.");
        if(cell.IsEmpty()) return null;
        DateTime date;
        if(cell.DataType==XLDataType.DateTime) date=cell.GetDateTime();
        else if(cell.DataType==XLDataType.Number) date=DateTime.FromOADate(cell.GetDouble());
        else if(!DateTime.TryParseExact(cell.GetString().Trim(),["d.M.yyyy","dd.MM.yyyy","yyyy-MM-dd"],Sk,DateTimeStyles.None,out date))
            throw Bad(r,$"Neplatný dátum v stĺpci {c}.");
        if(date.Year<1900||date.Year>2200) throw Bad(r,$"Dátum mimo rozsahu v stĺpci {c}.");
        return date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    public static DateOnly? NextCalibration(DateOnly? last,int? months)=>
        last.HasValue&&months is >0?last.Value.AddMonths(months.Value):null;
    public static string DueState(DateOnly? due,DateOnly today)=>
        due==null?"unknown":due<today?"overdue":due.Value.DayNumber-today.DayNumber<=30?"due30":due.Value.DayNumber-today.DayNumber<=60?"due60":"in_date";
    static InvalidDataException Bad(IXLRow r,string msg)=>new($"Riadok {r.RowNumber()}: {msg}");
    static long Department(SqliteConnection db,SqliteTransaction tx,string name)
    {
        var key=name.Normalize().ToUpperInvariant();
        Run(db,tx,"INSERT INTO department(name,normalized_name) VALUES($p0,$p1) ON CONFLICT(normalized_name) DO NOTHING",name,key);
        using var cmd=Command(db,tx,"SELECT id FROM department WHERE normalized_name=$p0",key);
        return (long)cmd.ExecuteScalar()!;
    }
    static void Audit(SqliteConnection db,SqliteTransaction tx,string type,string key,object value)=>
        Insert(db,tx,"audit_log",["occurred_at","actor","entity_type","entity_key","action","new_value"],
        [DateTimeOffset.UtcNow.ToString("O"),Environment.UserName,type,key,"staged_import",JsonSerializer.Serialize(value)]);
    static long Insert(SqliteConnection db,SqliteTransaction tx,string table,string[] cols,object?[] values)
    {
        var sql=$"INSERT INTO {table} ({string.Join(",",cols)}) VALUES ({string.Join(",",Enumerable.Range(0,cols.Length).Select(i=>$"$p{i}"))})";
        Run(db,tx,sql,values);
        using var cmd=Command(db,tx,"SELECT last_insert_rowid()");
        return (long)cmd.ExecuteScalar()!;
    }
    static SqliteCommand Command(SqliteConnection db,SqliteTransaction? tx,string sql,params object?[] values)
    {
        var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandText=sql;
        for(int i=0;i<values.Length;i++) cmd.Parameters.AddWithValue($"$p{i}",values[i]??DBNull.Value);
        return cmd;
    }
    static void Run(SqliteConnection db,SqliteTransaction? tx,string sql,params object?[] values)
    { using var cmd=Command(db,tx,sql,values);cmd.ExecuteNonQuery(); }
    static void SelfTest()
    {
        if(NextCalibration(new DateOnly(2024,1,31),1)!=new DateOnly(2024,2,29)||
           DueState(new DateOnly(2026,1,1),new DateOnly(2026,1,2))!="overdue"||
           DueState(new DateOnly(2026,1,31),new DateOnly(2026,1,1))!="due30"||
           DueState(new DateOnly(2026,3,2),new DateOnly(2026,1,1))!="due60"||
           DueState(null,new DateOnly(2026,1,1))!="unknown")
            throw new Exception("Test termínov zlyhal.");
        using var wb=new XLWorkbook();
        var s=wb.AddWorksheet("Evidencia meradiel");
        for(int i=0;i<Instruments.Length;i++) s.Cell(4,i+1).Value=Instruments[i];
        var r=wb.AddWorksheet("Príjem meradiel");
        for(int i=0;i<Receipts.Length;i++) r.Cell(4,i+1).Value=Receipts[i];
        for(int i=5;i<=6;i++)
        {
            s.Cell(i,2).Value="DEMO-"+i;s.Cell(i,3).Value="Test instrument";s.Cell(i,4).Value="Test manufacturer";
            s.Cell(i,6).Value="N/A";s.Cell(i,7).Value="Demo";
            s.Cell(i,8).Value=new DateTime(2026,1,1);s.Cell(i,9).Value=12;
        }
        r.Cell(5,1).Value="DEMO-RECEIPT";r.Cell(5,2).Value=new DateTime(2026,1,2);
        r.Cell(5,3).Value="Demo";r.Cell(5,6).Value=2;r.Cell(5,8).Value="DEMO-5, DEMO-6";
        using(var db=new SqliteConnection("Data Source=:memory:;Foreign Keys=True"))
        {
            db.Open();Stage(wb,db);
            using var cmd=Command(db,null,"SELECT COUNT(*) FROM receipt_instrument");
            if((long)cmd.ExecuteScalar()! !=2) throw new Exception("Receipt test failed");
            bool blocked=false;
            try { Run(db,null,"DELETE FROM audit_log"); } catch(SqliteException) { blocked=true; }
            if(!blocked) throw new Exception("Audit delete was allowed");
        }
        s.Cell(6,2).Value="DEMO-5";
        using(var db=new SqliteConnection("Data Source=:memory:;Foreign Keys=True"))
        {
            db.Open();bool blocked=false;
            try { Stage(wb,db); } catch(InvalidDataException) { blocked=true; }
            if(!blocked) throw new Exception("Duplicate test failed");
        }
        Console.WriteLine("Self-test OK");
    }
}
