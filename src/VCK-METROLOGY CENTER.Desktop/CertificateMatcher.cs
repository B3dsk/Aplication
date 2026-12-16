using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
namespace CckMc.Desktop;
internal sealed record BatchAsset(string Id,string Serial,string State);
internal sealed record BatchCandidate(string Path,string Hash,string Serial,string? Asset,string Status,string Detail,bool Automatic,string CertificateNumber="",string CertificateShort="");
internal static class CertificateMatcher
{
    internal const int MaximumFiles=100;
    const int MaxText=1_000_000;
    static readonly Regex SerialLabel=new(@"(?<![\p{L}\p{N}])(?:serial[\s-]*(?:number|no\.?|nr\.?|#|id)|serial(?=\s*[:=])|s[eé]riov[eé]\s*(?:[cč][ií]slo|[cč]\.)|v[yý]robn[eéíi]\s*[cč]\.|fabr\.?\s*[- ]?nr\.?|ser\.?\s*[- ]?no\.?|výrobné\s*číslo(?:\s*[,/]\s*evidenčné\s*číslo)?|výrobní\s*číslo(?:\s*[,/]\s*evidenční\s*číslo)?|výr\.?\s*č\.?|seriennummer|serien[- ]?nr\.?|fabriknummer|numéro\s+de\s+série|n[°º]\s*de\s*série|numero\s+di\s+serie|matricola|número\s+de\s+serie|s\s*[/\.]\s*n\.?|sn(?=\s*[:#=]))\s*[:#=]?\s*([A-Z0-9][A-Z0-9._/\-]{0,99})(?![A-Z0-9._/\-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex AssetLabel=new(@"(?<![\p{L}\p{N}])(?:asset\s*(?:id|number|no\.?)|maximo\s*(?:asset\s*)?(?:number|id)|id\s*meradla|id\s*měřidla)\s*[:#=]?\s*([A-Z0-9][A-Z0-9._/\-]{0,99})(?![A-Z0-9._/\-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex ToolSerial=new(@"(?<![\p{L}\p{N}])tool\s*(?:s\s*/\s*n|serial\s*(?:number|no\.?|nr\.?))\s*[:#=]?\s*([A-Z0-9][A-Z0-9._/\-]{0,99})(?![A-Z0-9._/\-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex TestObject=new(@"\btest\s+object\s*:",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex CmkHeading=new(@"\bcm\s*/\s*cmk\s+test\b",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex CmkReference=new(@"\b(?:measuring\s+device|transducer)\b",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex CertificateNumberLabel=new(
        @"(?<![\p{L}\p{N}])(?:(?:certificate(?:\s+of\s+calibration)?|cert\.?|certifikát|kalibračn[ýí]\s+list|(?:kalibrier)?zertifikat|kalibrierschein)[\s-]*(?:nr\.?|no\.?|number|id|číslo|č\.?|#|n[°º]|:)|(?:číslo|č\.)\s+(?:kalibračného\s+|kalibračního\s+)?certifikátu)\s*[:#=]?\s*([A-Z0-9][A-Z0-9_/.-]{1,99})(?![\p{L}\p{N}_/.-])",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex ReferenceHeading=new(
        @"^\s*(?:(?:master|reference)\s+(?:equipment|instruments?|standards?|devices?)|standards?\s+used|(?:použit[eéý]|referenčn[éeí])\s+(?:etal[oó]ny?|meradl[aá]|měřidla)|referenzger(?:ae|ä|a)te?|gebrauchsnormal)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex SubjectHeading=new(
        @"^\s*(?:equipment calibrated|(?:device|instrument|unit|equipment) under test|calibrated (?:instrument|device|equipment)|predmet kalibrácie|předmět kalibrace|kalibrované (?:meradlo|měřidlo)|pr[uü]fling|test object|dut)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static string WithoutReferences(string text)
    {
        var result=new StringBuilder();
        bool reference=false;
        using var lines=new StringReader(text);
        while(lines.ReadLine() is string line){
            if(ReferenceHeading.IsMatch(line))reference=true;
            else if(SubjectHeading.IsMatch(line))reference=false;
            if(!reference)result.AppendLine(line);
        }
        return result.ToString();
    }
    static readonly Regex LastHeading=new(@"^\s*(?:calibration|calibrated|cal\.?|test|inspection|verification|service|check|date)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static IEnumerable<string> SerialValues(Regex label,string text,BatchAsset[] assets)
    {
        foreach(Match match in label.Matches(text)){
            var value=Key(match.Groups[1].Value);
            // Adjacent PDF column headers can read as "Serial number Last calibration".
            if(value=="LAST" && LastHeading.IsMatch(text.AsSpan(match.Index+match.Length))
                && !assets.Any(a=>string.Equals(a.Serial?.Trim(),value,StringComparison.OrdinalIgnoreCase)))continue;
            yield return value;
        }
    }
    static string Key(string value)=>value.Trim().Normalize().ToUpperInvariant();
    static string[] Values(Regex re,string text)=>re.Matches(text).Select(m=>Key(m.Groups[1].Value)).Distinct(StringComparer.Ordinal).ToArray();
    static readonly Regex CertificateLabel=new(@"(?:k\s*a\s*l\s*i\s*b\s*r\s*a\s*č\s*n\s*[ýí]\s+c\s*e\s*r\s*t\s*i\s*f\s*i\s*k\s*á\s*t|calibration\s+certificate)\s*(?:č\.?|no\.?|number|#)\s*[:.]?\s*([0-9][A-Z0-9_/.-]{1,99})",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    internal static BatchCandidate Match(string path,string hash,string text,BatchAsset[] assets)
    {
        text=text.Normalize().Replace("\u00ad","").Replace('\u2011','-').Replace('\u2010','-');
        var result=MatchSerial(path,hash,text,assets);
        var numbers=Values(CertificateLabel,text).Concat(Values(CertificateNumberLabel,text).Where(n=>n.Any(char.IsDigit))).Distinct(StringComparer.Ordinal).ToArray();
        if(numbers.Length>1)return result with {Automatic=false,Status="Ručná kontrola",Detail="Viac čísel certifikátu."};
        if(numbers.Length==0)return result;
        var full=numbers[0];var shortNumber=full.Split('/')[0];
        var stem=Path.GetFileNameWithoutExtension(path);
        result=result with {CertificateNumber=full,CertificateShort=shortNumber};
        if(Regex.IsMatch(stem,@"^\d+$")&&stem!=shortNumber)return result with {Automatic=false,Status="Ručná kontrola",Detail="Názov PDF nesúhlasí s číslom certifikátu."};
        return result;
    }
    static BatchCandidate MatchSerial(string path,string hash,string text,BatchAsset[] assets)
    {
        if(string.IsNullOrWhiteSpace(text))return new(path,hash,"",null,"Vyžaduje OCR","Dokument nemá čitateľnú textovú vrstvu.",false);
        var subject=text;
        var test=TestObject.Match(text);
        var cmk=CmkHeading.Match(text);
        if(test.Success){
            subject=text[test.Index..];
            if(!subject.Split('\n').Any(line=>ReferenceHeading.IsMatch(line)))return new(path,hash,"",null,"Ručná kontrola","Chýba hranica referenčných zariadení.",false);
        }else if(cmk.Success){
            var end=CmkReference.Match(text,cmk.Index+cmk.Length);
            if(!end.Success)return new(path,hash,"",null,"Ručná kontrola","Chýba hranica referenčných zariadení.",false);
            subject=text.Substring(cmk.Index,end.Index-cmk.Index);
        }
        subject=WithoutReferences(subject);
        var serials=SerialValues(SerialLabel,subject,assets).Concat(SerialValues(ToolSerial,subject,assets)).Distinct(StringComparer.Ordinal).ToArray();var assetIds=Values(AssetLabel,subject);var serial=string.Join(", ",serials);
        if(serials.Length!=1||assetIds.Length>1)return new(path,hash,serial,null,"Ručná kontrola",serials.Length==0?"Sériové číslo sa nenašlo.":"Viac identifikátorov v dokumente.",false);
        var matches=assets.Where(a=>!string.IsNullOrWhiteSpace(a.Serial)&&Key(a.Serial)==serials[0]).ToArray();
        if(matches.Length!=1)return new(path,hash,serial,null,"Ručná kontrola",matches.Length==0?"Sériové číslo nie je v evidencii.":"Sériové číslo nie je jednoznačné.",false);
        var a=matches[0];
        if(a.State=="retired")return new(path,hash,serial,null,"Ručná kontrola","Meradlo je vyradené.",false);
        if(assetIds.Length==1&&Key(a.Id)!=assetIds[0])return new(path,hash,serial,null,"Ručná kontrola","Asset ID nesúhlasí so sériovým číslom.",false);
        if(serials[0].Length<3)return new(path,hash,serial,a.Id,"Ručná kontrola","Krátke sériové číslo – potvrďte ručne.",false);
        return new(path,hash,serial,a.Id,"Jednoznačná zhoda","Presná zhoda označeného sériového čísla.",true);
    }
    internal static byte[] ReadBytes(string path)
    {
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(f.Length<1||f.Length>LocalRecords.MaxAttachment)throw new InvalidDataException("Súbor musí mať 1 B až 20 MB.");
        var bytes=new byte[(int)f.Length];f.ReadExactly(bytes);return bytes;
    }
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    // PDF drawing order can put the section titles after all their data.
    static string PageText(UglyToad.PdfPig.Content.Page page)
    {
        var original=ContentOrderTextExtractor.GetText(page);
        if(original.Length>MaxText)throw new InvalidDataException("Dokument prekračuje limit textu.");
        var words=page.GetWords().OrderByDescending(w=>w.BoundingBox.Bottom).ToArray();
        if(words.Length==0)return original;
        var rows=new StringBuilder();
        for(int i=0;i<words.Length;){
            var box=words[i].BoundingBox;
            int end=i+1;
            while(end<words.Length && box.Bottom-words[end].BoundingBox.Bottom<=Math.Clamp(box.Height*0.4,1,4))end++;
            rows.AppendLine(string.Join(" ",words[i..end].OrderBy(w=>w.BoundingBox.Left).Select(w=>w.Text)));
            i=end;
        }
        return rows.ToString();
    }
    internal static string Extract(string path,byte[] bytes,CancellationToken cancel)
    {
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(ext==".pdf"){
            using var doc=PdfDocument.Open(bytes);
            if(doc.NumberOfPages>200)throw new InvalidDataException("PDF má viac ako 200 strán.");
            var text=new StringBuilder();
            foreach(var page in doc.GetPages()){
                cancel.ThrowIfCancellationRequested();text.AppendLine(PageText(page));
                if(text.Length>MaxText)throw new InvalidDataException("Dokument prekračuje limit textu.");
            }
            return text.ToString();
        }
        if(ext==".txt"){
            using var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true);
            var buffer=new char[MaxText+1];int n=reader.ReadBlock(buffer,0,buffer.Length);
            if(n>MaxText)throw new InvalidDataException("Dokument prekračuje limit textu.");
            return new string(buffer,0,n);
        }
        if(ext==".docx"){
            using var zip=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
            var entry=zip.GetEntry("word/document.xml")??throw new InvalidDataException("Dokument nemá čitateľnú textovú vrstvu.");
            if(entry.Length>16_000_000)throw new InvalidDataException("Dokument prekračuje limit textu.");
            using var stream=entry.Open();using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16_000_000});
            var doc=XDocument.Load(reader);var text=new StringBuilder();
            foreach(var paragraph in doc.Descendants().Where(x=>x.Name.LocalName=="p")){
                cancel.ThrowIfCancellationRequested();text.AppendLine(string.Concat(paragraph.Descendants().Where(x=>x.Name.LocalName=="t").Select(x=>x.Value)));
                if(text.Length>MaxText)throw new InvalidDataException("Dokument prekračuje limit textu.");
            }
            return text.ToString();
        }
        return "";
    }
    internal static BatchCandidate Inspect(string path,BatchAsset[] assets,HashSet<string> hashes,CancellationToken cancel)
    {
        string hash="";
        try{
            cancel.ThrowIfCancellationRequested();var bytes=ReadBytes(path);hash=Hash(bytes);
            if(!hashes.Add(hash))return new(path,hash,"",null,"Duplicita","Rovnaký obsah už existuje alebo je vo výbere.",false);
            if(Path.GetExtension(path).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))return new(path,hash,"",null,"Ručná kontrola","Excel vyžaduje ručné potvrdenie.",false);
            return Match(path,hash,Extract(path,bytes,cancel),assets);
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){return new(path,hash,"",null,"Chyba čítania",ex.Message,false);}
    }
    internal static void Verify()
    {
        var assets=new[]{new BatchAsset("A-1","SN-123","valid"),new BatchAsset("A-2","SN-1234","valid"),new BatchAsset("A-3","456","retired")};
        BatchCandidate M(string text)=>Match("demo.pdf","HASH",text,assets);
        if(!M("Serial number: SN-123\nAsset ID: A-1").Automatic||M("Serial number: SN-1234").Asset!="A-2")throw new Exception("Exact serial match failed");
        if(M("Serial number: SN-123\nAsset ID: A-2").Automatic||M("Serial number: SN-123\nS/N: SN-1234").Automatic||M("Serial number: 456").Automatic||M("Certificate SN-123").Automatic||M("").Automatic)throw new Exception("Unsafe match accepted");
        if(!M("Výrobné číslo, evidenčné číslo : SN-123, -").Automatic)throw new Exception("Combined serial label failed");
        if(M("Sériové číslo: SN-123").Asset!="A-1"||M("Seriennummer: SN-123").Asset!="A-1")throw new Exception("Multilingual match failed");
        if(Match("demo.pdf","HASH","S/N: SN-123",assets.Append(new BatchAsset("A-4","SN-123","valid")).ToArray()).Automatic)throw new Exception("Duplicate serial accepted");
        var cert=Match("00123.pdf","HASH","K A L I B R A Č N Ý C E R T I F I K Á T\nč. 00123/6-TEST/26\nVýrobné číslo, evidenčné číslo: SN-123, -",assets);
        if(!cert.Automatic||cert.CertificateNumber!="00123/6-TEST/26"||cert.CertificateShort!="00123"||cert.Asset!="A-1")throw new Exception("Certificate identity failed");
        if(Match("00999.pdf","HASH","Calibration certificate No. 00123/6-TEST/26\nSerial number: SN-123",assets).Automatic)throw new Exception("Certificate filename mismatch accepted");
        if(!M("Test Certificate\nCertificate nr X12345\nTest object: Power tool\nSerial number: SN-123\nReference Equipment:\nSerial Number: SN-1234").Automatic)throw new Exception("Test object serial selection failed");
        if(!M("Cm/Cmk Test\nTool S/N: SN-123\nMeasuring device\nSerial number: SN-1234\nTransducer\nSerial number: 456").Automatic)throw new Exception("Tool serial selection failed");
        if(M("Test object: Power tool\nReference Equipment:\nSerial Number: SN-123").Automatic)throw new Exception("Reference serial accepted");
        if(M("Cm/Cmk Test\nTool S/N: UNKNOWN\nMeasuring device\nSerial number: SN-123").Automatic)throw new Exception("Reference fallback accepted");
        if(M("Test Certificate\nCertificate nr X12345\nTest object: Power tool\nSerial number: SN-123\nReference Equipment:").CertificateNumber!="X12345")throw new Exception("Alphanumeric certificate number failed");
        foreach(var label in new[]{"Serial #","SN:","S.N.","Výr. č.","Fabriknummer","Numéro de série","Numero di serie","Número de serie"})
            if(!M(label+" SN-123").Automatic)throw new Exception("Serial alias failed: "+label);
        if(M("SN: SN-123\nFabriknummer: SN-1234").Automatic)throw new Exception("Ambiguous aliases accepted");
        if(M("Serial number: SN-123\nSerial number: LAST").Automatic)throw new Exception("Unqualified LAST discarded");
        if(M("Serial number: SN-123\nSerial number Last calibration\nSerial number: SN-1234").Automatic)throw new Exception("Conflicting serial ignored");
        if(M("Číslo certifikátu: BM_123/26\nS/N: SN-123").CertificateNumber!="BM_123/26")throw new Exception("Slovak certificate label failed");
        foreach(var label in new[]{"Serial-ID","Ser. No.","Sériové č.","Výrobní č.","Fabr.-Nr."})
            if(M(label+": SN-123").Asset!="A-1")throw new Exception("Serial field failed: "+label);
        foreach(var reference in new[]{"Reference standards","Master equipment used","Použité etalóny","Referenzgeräte"}){
            if(M(reference+"\nSerial number: SN-123").Automatic)throw new Exception("Reference-only match");
            if(M("S/N: SN-123\n"+reference+"\nS/N: SN-1234").Asset!="A-1")throw new Exception("Reference section leaked");
            if(M("S/N: SN-123\n"+reference+"\nS/N: 456\nDevice under test\nS/N: SN-1234").Automatic)throw new Exception("Second instrument skipped");
        }
        VerifyPdfLayouts(assets);
        var builder=new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var page=builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        var font=builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        page.AddText("Serial number: 1010111",12,new UglyToad.PdfPig.Core.PdfPoint(50,700),font);
        page.AddText("Serial number Last calibration",12,new UglyToad.PdfPig.Core.PdfPoint(50,650),font);
        page.AddText("Certificate No.: BM-101/26",12,new UglyToad.PdfPig.Core.PdfPoint(50,600),font);
        var extracted=Extract("test.pdf",builder.Build(),CancellationToken.None);
        var sample=Match("Test_01_BM.pdf","HASH",extracted,[new BatchAsset("B","1010111","valid")]);
        if(sample.CertificateNumber!="BM-101/26")throw new Exception("PDF certificate number missing");
        if(!sample.Automatic||sample.Serial!="1010111"||sample.Asset!="B")throw new Exception("PDF column header treated as serial");
    }
    static void VerifyPdfLayouts(BatchAsset[] assets)
    {
        foreach(var (serial,certificate,reference) in new[]{
            ("Ser. No.","Certificate of Calibration No.: AB-321","Reference standards"),
            ("Serien-Nr.","Kalibrierschein-Nr.: AB-321","Referenzgeraete"),
            ("Serial-ID","Certificate ID: AB-321","Master Equipment")})
        {
            var builder=new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            var page=builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            var font=builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
            void Put(string text,int x,int y)=>page.AddText(text,11,new UglyToad.PdfPig.Core.PdfPoint(x,y),font);
            // Draw the two values before their labels, as spreadsheet PDF exports can do.
            Put("SN-1234",300,500);
            Put("SN-123",300,650);
            Put(certificate,50,720);
            Put(serial,50,650);
            Put(reference,50,550);
            Put("S/N:",50,500);
            var text=Extract("document.pdf",builder.Build(),CancellationToken.None);
            var result=Match("document.pdf","HASH",text,assets);
            if(!result.Automatic||result.Asset!="A-1"||result.CertificateNumber!="AB-321")
                throw new Exception("PDF layout failed: "+serial);
        }
    }
}
