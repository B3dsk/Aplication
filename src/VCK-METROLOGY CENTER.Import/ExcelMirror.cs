using System.Globalization;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;

namespace CckMc;

/// <summary>Full offline mirror for authorized workshop/IT users only.</summary>
public static class ExcelMirror
{
    const string FileName="VCK-MC.xlsx";
    const string Marker="VCK-MC GENERATED MIRROR v1";
    public static string Publish(string database,string directory)
    {
        if(!File.Exists(database)) throw new FileNotFoundException("Databáza neexistuje.");
        var root=Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        var target=Path.Combine(root,FileName);
        var previous=Path.Combine(root,"VCK-MC.predchadzajuca.xlsx");
        var temp=Path.Combine(root,$".vckmc-{Guid.NewGuid():N}.xlsx");
        using var gate=new FileStream(Path.Combine(root,".vckmc-mirror.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        // Never overwrite an arbitrary or manually substituted workbook.
        if(File.Exists(target))
        {
            using var old=new XLWorkbook(target);
            if(!old.TryGetWorksheet("Informácie",out var sheet)||sheet.Cell("A1").GetString()!=Marker)
                throw new InvalidOperationException("Cieľový Excel nie je vytvorený aplikáciou. Zvoľte samostatný priečinok.");
        }
        try
        {
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder
            {DataSource=Path.GetFullPath(database),Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
            db.Open();
            using var tx=db.BeginTransaction(deferred:true);
            using var wb=new XLWorkbook();
            var info=wb.AddWorksheet("Informácie");
            info.Cell("A1").Value=Marker;
            info.Cell("A2").Value="VCK-METROLOGY CENTER – offline evidencia";
            info.Cell("A3").Value="Vygenerované UTC";
            info.Cell("B3").Value=DateTimeOffset.UtcNow.ToString("O");
            info.Cell("A4").Value="Iba na čítanie. Databáza je autoritatívna; zmeny v Exceli sa neimportujú.";
            info.Cell("A5").Value="Úplný výstup pre autorizovanú dielňu/IT, nie pre účty oddelení.";
            info.Cell("A6").Value="Certifikáty PDF, účty a audit nie sú súčasťou tohto súboru.";
            info.Column(1).Width=95;info.Column(2).Width=36;
            var instruments=Write(wb,db,tx,"Evidencia meradiel",
            """
            SELECT i.asset_id AS 'ID meradla',i.name AS 'Typ meradla',i.manufacturer AS 'Výrobca',
            i.model AS 'Model',i.serial AS 'Sériové číslo',d.name AS 'Oddelenie',
            i.measurement_range AS 'Merací rozsah',i.purpose AS 'Účel použitia',
            i.responsible_person AS 'Zodpovedná osoba',i.category AS 'Kategória',
            i.usage_state AS 'Používanie',i.calibration_mode AS 'Typ kalibrácie',
            i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',
            i.operational_check_months AS 'Prevádzková kontrola (mesiace)',
            i.intermediate_check_months AS 'Medzikalibračná kontrola (mesiace)',
            /*effective*/i.metrological_state AS 'Metrologický stav',i.source_result AS 'Výsledok kalibrácie',
            i.certificate_number AS 'Číslo certifikátu',i.label_present AS 'Kalibračná nálepka',
            i.label_type AS 'Druh nálepky',i.notes AS 'Poznámka',i.line AS 'Linka',
            i.station AS 'Stanica',i.tool_id AS 'Tool ID',i.needs_review AS 'Vyžaduje kontrolu'
            FROM instrument i JOIN department d ON d.id=i.department_id ORDER BY i.asset_id
            """);
            instruments.Cell(1,27).Value="Ďalšia kalibrácia";
            instruments.Cell(1,28).Value="Stav termínu";
            var today=DateOnly.FromDateTime(DateTime.Today);
            for(int row=2;row<=(instruments.LastRowUsed()?.RowNumber()??1);row++)
            {
                var last=DateOnly.TryParseExact(instruments.Cell(row,13).GetString(),"yyyy-MM-dd",
                    CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsed)?parsed:(DateOnly?)null;
                var months=instruments.Cell(row,14).TryGetValue<int>(out var m)?m:(int?)null;
                var due=Program.NextCalibration(last,months);
                if(due.HasValue)
                {
                    instruments.Cell(row,27).Value=due.Value.ToDateTime(TimeOnly.MinValue);
                    instruments.Cell(row,27).Style.DateFormat.Format="dd.MM.yyyy";
                }
                instruments.Cell(row,28).Value=Program.DueState(due,today) switch
                {"overdue"=>"Po termíne","due30"=>"Do 30 dní","due60"=>"Do 60 dní","in_date"=>"V termíne",_=>"Neurčené"};
            }
            Format(instruments,28);
            Write(wb,db,tx,"História kalibrácií",
            """
            SELECT i.asset_id AS 'ID meradla',d.name AS 'Aktuálne oddelenie',c.calibration_date AS 'Dátum',
            c.performer AS 'Vykonal',c.result AS 'Výsledok',c.certificate_number AS 'Číslo certifikátu',
            c.source AS 'Zdroj'
            FROM calibration c JOIN instrument i ON i.id=c.instrument_id JOIN department d ON d.id=i.department_id
            ORDER BY i.asset_id,c.calibration_date,c.id
            """);
            Write(wb,db,tx,"Príjem a výdaj",
            """
            SELECT r.receipt_number AS 'Číslo príjmu',r.received_on AS 'Prijaté',d.name AS 'Oddelenie pri príjme',
            r.handed_by AS 'Odovzdal',r.instrument_name AS 'Názov meradla',r.quantity AS 'Počet',
            r.manufacturer_type AS 'Výrobca / typ',
            (SELECT group_concat(i.asset_id,', ') FROM receipt_instrument ri JOIN instrument i ON i.id=ri.instrument_id WHERE ri.receipt_id=r.id) AS 'ID meradiel',
            r.requested_action AS 'Požadovaný úkon',r.intake_condition AS 'Stav pri príjme',
            r.damage_notes AS 'Poškodenie',r.label_due_date AS 'Termín podľa štítku',
            r.received_by AS 'Prevzal',r.workflow_state AS 'Stav',r.released_on AS 'Vydané',
            r.returned_to AS 'Prevzal späť',r.notes AS 'Poznámka'
            FROM receipt r JOIN department d ON d.id=r.department_id ORDER BY r.received_on,r.receipt_number
            """);
            tx.Commit();
            wb.SaveAs(temp);
            // Confirm workbook is readable before replacing the last good copy.
            using(var check=new XLWorkbook(temp))
                if(check.Worksheets.Count!=4) throw new InvalidDataException("Neúplný Excel.");
            if(File.Exists(target)) File.Replace(temp,target,previous);
            else File.Move(temp,target);
            return target;
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    static IXLWorksheet Write(XLWorkbook wb,SqliteConnection db,SqliteTransaction tx,string name,string sql)
    {
        var sheet=wb.AddWorksheet(name);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;cmd.CommandText=sql.Contains("/*effective*/",StringComparison.Ordinal)?sql.Replace("/*effective*/i.metrological_state",InstrumentStatus.EffectiveSql(db,tx)):sql;
        using var reader=cmd.ExecuteReader();
        for(int col=0;col<reader.FieldCount;col++) sheet.Cell(1,col+1).Value=reader.GetName(col);
        int row=2;
        while(reader.Read())
        {
            if(row>1048576) throw new InvalidDataException("Prekročený limit riadkov Excelu.");
            for(int col=0;col<reader.FieldCount;col++)
            {
                if(reader.IsDBNull(col)) continue;
                var value=reader.GetValue(col);
                var cell=sheet.Cell(row,col+1);
                // Assign literal text, never user-controlled formulas.
                if(value is long n) cell.Value=n;
                else if(value is double d) cell.Value=d;
                else cell.Value=Convert.ToString(value,CultureInfo.InvariantCulture)??"";
            }
            row++;
        }
        if(name!="Evidencia meradiel") Format(sheet,reader.FieldCount);
        return sheet;
    }
    static void Format(IXLWorksheet sheet,int columns)
    {
        var header=sheet.Range(1,1,1,columns);
        header.Style.Font.Bold=true;
        header.Style.Fill.BackgroundColor=XLColor.FromHtml("#183B56");
        header.Style.Font.FontColor=XLColor.White;
        sheet.SheetView.FreezeRows(1);
        sheet.Range(1,1,Math.Max(1,sheet.LastRowUsed()?.RowNumber()??1),columns).SetAutoFilter();
        for(int i=1;i<=columns;i++) sheet.Column(i).Width=24;
    }
}
