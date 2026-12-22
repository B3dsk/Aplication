using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CckMc.Desktop;

internal sealed record CertificateDates(DateOnly? Date=null,DateOnly? Due=null,string Performer="",string Result="",string Detail="");

internal static class CertificateDateReader
{
    // European numeric dates and ISO timestamps. Never infer a date from an unlabelled number.
    const string Number=@"(?<!\d)(?:\d{4}\s*-\s*\d{1,2}\s*-\s*\d{1,2}|\d{1,2}\s*[./-]\s*\d{1,2}\s*[./-]\s*\d{4})(?!\d)";
    const string TestDate=@"(?:date\s+of\s+test|test\s+date)";
    // Atlas Copco's document-level tool test declaration follows the reference equipment table.
    // Reopen only the labelled test date in this footer, never dates of the reference equipment.
    static readonly Regex TestDeclaration=new(@"^this\s+document\s+certifies\s+that\s+the\s+tool\s+has\s+been\s+tested\b",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    const string Calibration=@"datum\s+(?:vykonania\s+|provedeni\s+)?kalibrac(?:ie|e|i)|(?:date\s+of\s+calibration|calibration\s+date|calibrated\s+on|test\s+date|date\s+of\s+test|kalibrierdatum|datum\s+der\s+kalibrierung|date\s+d['’ ]etalonnage)";
    const string Next=@"(?:datum\s+(?:nasledujucej|dalsej|pristi|nasledujici)\s+kalibrac(?:ie|e|i)|nasledujuca\s+kalibracia|dalsia\s+kalibracia|pristi\s+kalibrace)|(?:next\s+calibration(?:\s+date)?|calibration\s+due(?:\s+date)?|due\s+date|valid\s+until|platnost\s+do|kalibrierung\s+fallig|nachste\s+kalibrierung)";
    static readonly Regex DatePattern=new(Number,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    static string Fold(string value)=>new string(value.Normalize(NormalizationForm.FormD).Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant().Replace('\u00a0',' ');
    internal static string Display(DateOnly? value)=>value?.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture)??"";
    internal static bool TryDate(string value,out DateOnly date)
    {
        value=Regex.Replace(value.Trim(),@"\s+","");
        return DateOnly.TryParseExact(value,new[]{"yyyy-M-d","d.M.yyyy","d/M/yyyy","d-M-yyyy"},CultureInfo.InvariantCulture,DateTimeStyles.None,out date)&&date.Year>=1900;
    }
    static DateOnly[] Values(string value)=>DatePattern.Matches(value).Select(m=>TryDate(m.Value,out var d)?(DateOnly?)d:null).Where(d=>d.HasValue).Select(d=>d!.Value).Distinct().ToArray();
    internal static CertificateDates Read(string text)
    {
        var lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        var actual=new HashSet<DateOnly>();var due=new HashSet<DateOnly>();
        bool cmk=false,reference=false;int testFooterUntil=-1;string performer="",result="";bool resultConflict=false;
        for(int i=0;i<lines.Length;i++){
            var line=Fold(lines[i]).Trim();
            if(Regex.IsMatch(line,@"^cm\s*/\s*cmk\s+test\b")){cmk=true;reference=false;testFooterUntil=-1;}
            if(Regex.IsMatch(line,@"^(?:reference\s+(?:equipment|standards?|instruments?)|master\s+equipment|measuring\s+device|transducer|referencne\s+meradla|referencni\s+meridla)\b")){reference=true;testFooterUntil=-1;}
            // Text extraction and OCR can wrap the declaration onto consecutive lines.
            var declaration=Regex.Match(line,@"\bthis(?:\s+document\b|\s*$)");
            if(reference&&declaration.Success&&TestDeclaration.IsMatch(line[declaration.Index..]+" "+Fold(string.Join(" ",lines.Skip(i+1).Take(3)))))
                testFooterUntil=i+16;
            void Collect(string labels,HashSet<DateOnly> dates,bool generic=false){
                var match=Regex.Match(line,@"^(?:"+labels+@")\s*[:=]?\s*(?<tail>.*)$");
                if(!match.Success)return;
                var tail=match.Groups["tail"].Value;
                // The date must be the first value, not another labelled column.
                var inline=DatePattern.Match(tail);
                if(inline.Success&&inline.Index==0){dates.UnionWith(Values(inline.Value));return;}
                // PDF tables can put the label on one row and the value beneath it (IDEEX).
                if(i+1<lines.Length && !generic && !inline.Success){
                    var below=Fold(lines[i+1]).Trim();var next=DatePattern.Match(below);
                    if(next.Success&&next.Index==0)dates.UnionWith(Values(next.Value));
                }
            }
            // Reference sections stay excluded, even when the document-level test footer is found.
            // Accept only its explicit Date of test/Test date, not Calibration date or bare Date.
            if(reference){
                if(i<=testFooterUntil)Collect(TestDate,actual);
                continue;
            }
            Collect(Calibration,actual);
            Collect(Next,due);
            if(cmk)Collect(@"date\b",actual,true);
            var p=Regex.Match(line,@"^(?:vykonal|kalibroval|calibrated\s+by|performed\s+by|calibration\s+(?:provider|laboratory)|dodavatel\s+kalibracie|kalibrierlabor)\s*[:=]\s*(.+)$");
            if(p.Success&&performer.Length==0)performer=lines[i].Trim()[(p.Groups[1].Index)..].Trim();
            if(performer.Length==0&&Regex.IsMatch(line,@"^[\p{L}\p{N}].{1,100}\b(?:kalibracne\s+laboratorium|calibration\s+laboratory)\b")&&!line.Contains(":"))performer=lines[i].Trim();
            var r=Regex.Match(line,@"^(?:calibration\s+result|test\s+result|overall\s+result|vysledok\s+kalibracie|vysledek\s+kalibrace|kalibrierergebnis|statement\s+of\s+conformity)\s*[:=]\s*(.+?)\s*$");
            if(r.Success){
                var mapped=r.Groups[1].Value.TrimEnd('.') switch{
                    "pass" or "passed" or "conforming" or "vyhovuje"=>"Vyhovuje",
                    "fail" or "failed" or "nonconforming" or "non-conforming" or "nevyhovuje"=>"Nevyhovuje",
                    "vyhovuje s obmedzenim" or "vyhovuje s omezenim"=>"Vyhovuje s obmedzením",_=>""};
                if(mapped.Length>0){if(result.Length>0&&result!=mapped)resultConflict=true;result=mapped;}
            }
        }
        var date=actual.Count==1?(DateOnly?)actual.Single():null;
        var nextDue=due.Count==1?(DateOnly?)due.Single():null;
        var detail=actual.Count>1?"Viac dátumov kalibrácie – overte PDF.":date==null?"Dátum kalibrácie sa nenašiel.":"";
        if(date>DateOnly.FromDateTime(DateTime.Today)){date=null;detail="Dátum kalibrácie je v budúcnosti – overte PDF.";}
        if(nextDue!=null&&date!=null&&nextDue<=date){nextDue=null;detail+=" Neplatný nasledujúci termín.";}
        if(due.Count>1)detail+=" Viac nasledujúcich termínov.";
        return new(date,nextDue,performer,resultConflict?"":result,detail.Trim());
    }
    internal static CertificateDates Merge(CertificateDates original,CertificateDates ocr)
    {
        bool conflict=original.Date!=null&&ocr.Date!=null&&original.Date!=ocr.Date;
        bool ambiguous=original.Detail.StartsWith("Viac dátumov")||ocr.Detail.StartsWith("Viac dátumov");
        var date=conflict||ambiguous?null:original.Date??ocr.Date;
        var due=original.Due!=null&&ocr.Due!=null&&original.Due!=ocr.Due?null:original.Due??ocr.Due;
        string result=original.Result!=""&&ocr.Result!=""&&original.Result!=ocr.Result?"":original.Result!=""?original.Result:ocr.Result;
        return new(date,due,original.Performer!=""?original.Performer:ocr.Performer,result,
            conflict||ambiguous?"Text PDF a OCR: nejednoznačný dátum – overte PDF.":date==null?original.Detail:original.Date==null?"Dátum z OCR – overte PDF.":"");
    }
    internal static void Verify()
    {
        var cmk=Read("Cm/Cmk Test\nDate: 2020-06-09 11:39:14\nModel: TOOL-1\nMeasuring device\nDate: 2019-01-01");
        if(cmk.Date!=new DateOnly(2020,6,9))throw new Exception("Cm/Cmk ISO date");
        var lab=Read("Example - Kalibračné laboratórium, s.r.o.\nDátum prijatia meradla : 20. 11. 2020\nzo dňa 16. 12. 2020\nDátum kalibrácie: Hodnoty z protokolu prevzal:\n15. 12. 2020\nNasledujúca kalibrácia: 15.12.2021");
        if(lab.Date!=new DateOnly(2020,12,15)||!lab.Performer.Contains("Example"))throw new Exception("Laboratory footer date");
        if(Read("Dátum prijatia meradla: 20.11.2020\nDate: 2020-12-16").Date!=null)throw new Exception("Unrelated date accepted");
        if(Read("Calibration date: 2020-01-01\nCalibration date: 2020-01-02").Date!=null)throw new Exception("Conflicting dates accepted");
        if(Read("Calibration date: 31.02.2020").Date!=null)throw new Exception("Invalid date accepted");
        if(Read("Calibration date: 15/12/2020\nNext calibration date: 15/12/2021\nCalibration result: Pass").Due!=new DateOnly(2021,12,15))throw new Exception("Due date parsing");
        if(Merge(cmk,lab).Date!=null)throw new Exception("OCR disagreement accepted");
        var atlas=Read("Test Certificate\nTest object: Tool\nReference equipment\nCalibration date: 2024-08-01\nDate of test: 2024-08-02\nThe reference equipment used is traceable to national standards.\nThis document certifies that the tool has been tested and fully conforms to the Atlas Copco's test requirements.\nDate of test:             2025-10-28\nResponsible person:");
        if(atlas.Date!=new DateOnly(2025,10,28))throw new Exception("Atlas Copco final test date after reference equipment");
        var atlasOcr=Read("Reference equipment\nDate of test: 2024-08-02\nThis document certifies that the tool has\nbeen tested and fully conforms to the test requirements.\nDate of test:\n2025-10-28\nResponsible person:");
        if(atlasOcr.Date!=new DateOnly(2025,10,28))throw new Exception("Wrapped Atlas Copco footer/OCR date");
        if(Read("Reference equipment\nDate of test: 2024-08-02\nResponsible person:").Date!=null)
            throw new Exception("Reference equipment test date accepted without document declaration");
        if(Read("Reference equipment\nThis document certifies that the tool has been tested.\nCalibration date: 2024-08-01\nDate of test: 2025-10-28\nReference standards\nDate of test: 2024-09-01").Date!=new DateOnly(2025,10,28))
            throw new Exception("Reference calibration date leaked through document footer");
        if(Read("Test object\nDate of test: 2025-10-27\nReference equipment\nThis document certifies that the tool has been tested.\nDate of test: 2025-10-28").Date!=null)
            throw new Exception("Conflicting document test dates accepted");
    }
}
