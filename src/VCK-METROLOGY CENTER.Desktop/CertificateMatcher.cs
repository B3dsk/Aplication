using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
namespace CckMc.Desktop;
internal sealed record BatchAsset(string Id,string Serial,string State,string Manufacturer="",string Model="",string Name="");
internal sealed record BatchCandidate(string Path,string Hash,string Serial,string? Asset,string Status,string Detail,bool Automatic,string CertificateNumber="",string CertificateShort="",CertificateDates? Dates=null);
internal static class CertificateMatcher
{
    internal const int MaximumFiles=100;
    const int MaxText=1_000_000;
    static readonly Regex SerialLabel=new(@"(?<![\p{L}\p{N}])(?:serial\s*(?:number|no\.?|nr\.?|#)|sériové\s*číslo|výrobné\s*číslo(?:\s*[,/]\s*evidenčné\s*číslo)?|výrobní\s*číslo(?:\s*[,/]\s*evidenční\s*číslo)?|výr\.?\s*č\.?|seriennummer|serien[- ]?nr\.?|fabriknummer|numéro\s+de\s+série|n[°º]\s*de\s*série|numero\s+di\s+serie|matricola|número\s+de\s+serie|s\s*[/\.]\s*n\.?|sn(?=\s*[:#=]))\s*[:#=]?\s*([A-Z0-9][A-Z0-9._/\-]{0,99})(?![A-Z0-9._/\-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex AssetLabel=new(@"(?<![\p{L}\p{N}])(?:asset\s*(?:id|number|no\.?)|maximo\s*(?:asset\s*)?(?:number|id)|id\s*meradla|id\s*měřidla)\s*[:#=]?\s*([A-Z0-9][A-Z0-9._/\-]{0,99})(?![A-Z0-9._/\-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex ToolSerial=new(@"(?<![\p{L}\p{N}])tool\s*(?:s\s*/\s*n|serial\s*(?:number|no\.?|nr\.?))\s*[:#=]?\s*([A-Z0-9][A-Z0-9._/\-]{0,99})(?![A-Z0-9._/\-])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    static readonly Regex TestObject=new(@"\btest\s+object\b\s*:?",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex ReferenceSection=new(@"\b(?:reference\s+(?:equipment|standards?|instruments?)|master\s+equipment(?:\s+used\s+in\s+calibration)?|standards?\s+used(?:\s+in\s+calibration)?|referenčné\s+meradlá|referenční\s+měřidla)\b",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex CmkHeading=new(@"\bcm\s*/\s*cmk\s+test\b",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex CmkReference=new(@"\b(?:measuring\s+device|transducer)\b",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static readonly Regex TestCertificateNumber=new(@"\bcertificate\s*(?:nr\.?|no\.?|number)\s*[:#]?\s*([A-Z0-9][A-Z0-9/.-]{1,99})",RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
    static string Key(string value)=>value.Trim().Normalize().ToUpperInvariant();
    static string[] Values(Regex re,string text)=>re.Matches(text).Select(m=>Key(m.Groups[1].Value)).Distinct(StringComparer.Ordinal).ToArray();
    static readonly Regex CertificateLabel=new(@"(?:k\s*a\s*l\s*i\s*b\s*r\s*a\s*č\s*n\s*[ýí]\s+c\s*e\s*r\s*t\s*i\s*f\s*i\s*k\s*á\s*t|calibration\s+certificate)\s*(?:č\.?|no\.?|number|#)\s*[:.]?\s*([0-9][A-Z0-9/.-]{1,99})",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    internal static BatchCandidate Match(string path,string hash,string text,BatchAsset[] assets)
    {
        var result=MatchSerial(path,hash,text,assets) with {Dates=CertificateDateReader.Read(text)};
        {
            var subject=Regex.Split(text,ReferenceSection.ToString(),RegexOptions.IgnoreCase)[0];
            var heading=Regex.Match(subject,@"\bequipment\s+calibrated\b",RegexOptions.IgnoreCase);
            if(heading.Success)subject=Regex.Split(subject[(heading.Index+heading.Length)..],@"\bcalibration\s+values\b",RegexOptions.IgnoreCase)[0];
            string Field(string label){
                var m=Regex.Match(subject,@"(?im)\b(?:"+label+@")\s*[:=]?\s*([^\r\n]+)");
                return m.Success?Regex.Split(m.Groups[1].Value,@"\s+(?:serial\s+number|calibration\s+result|model|manufacturer|maker|make|brand|hersteller|výrobca|výrobce|značka|description|s/n)\b",RegexOptions.IgnoreCase)[0].Trim():"";
            }
            var manufacturer=Field("manufacturer|maker|make|brand|hersteller|fabrikat|marke|výrobca|výrobce|značka|marque|fabricant");
            var model=Field("model|model number|type|typ|modell");
            var name=Field("instrument name|equipment name|tool name|description|názov meradla|názov|název|bezeichnung");
            if(result.Asset!=null)result=result with {Detail=result.Detail+" | Výrobca: "+manufacturer+" | Model: "+model+" | Názov: "+name};
            if(result.Asset==null&&manufacturer.Length>0&&(model.Length>0||name.Length>0)){
                var matches=assets.Where(a=>a.State!="retired"&&Key(a.Manufacturer)==Key(manufacturer)&&((model.Length>0&&(Key(a.Model)==Key(model)||Key(a.Name)==Key(model)))||(name.Length>0&&Key(a.Name)==Key(name)))).ToArray();
                var serialMatches=assets.Where(a=>!string.IsNullOrWhiteSpace(a.Serial)&&result.Serial.Split(", ").Contains(Key(a.Serial))).ToArray();
                if(serialMatches.Length>0)matches=matches.Where(a=>serialMatches.Contains(a)).ToArray();
                if(matches.Length==1)result=result with {Asset=matches[0].Id,Automatic=false,Status="Ručná kontrola",Detail="Zhoda výrobcu a modelu: "+manufacturer+" / "+model+". Overte sériové číslo."};
            }
        }
        var numbers=Values(CertificateLabel,text).Concat(Values(TestCertificateNumber,text)).Distinct(StringComparer.Ordinal).ToArray();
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
        var subject=text.Replace('\u2011','-').Replace('\u2010','-').Replace('\u2013','-').Normalize(NormalizationForm.FormKC).Replace('\u00A0',' ');
        text=subject;
        var equipment=Regex.Match(text,@"\bequipment\s+calibrated\b",RegexOptions.IgnoreCase);
        var test=TestObject.Match(text);
        var cmk=CmkHeading.Match(text);
        if(equipment.Success){
            var end=Regex.Match(text[(equipment.Index+equipment.Length)..],@"\b(?:calibration\s+values|master\s+equipment|reference\s+equipment)\b",RegexOptions.IgnoreCase);
            int start=equipment.Index+equipment.Length;
            subject=end.Success?text.Substring(start,end.Index):text[start..];
        }else if(test.Success){
            var end=ReferenceSection.Match(text,test.Index+test.Length);
            if(!end.Success)return new(path,hash,"",null,"Ručná kontrola","Chýba hranica referenčných zariadení.",false);
            subject=text.Substring(test.Index,end.Index-test.Index);
        }else if(cmk.Success){
            var end=CmkReference.Match(text,cmk.Index+cmk.Length);
            if(!end.Success)return new(path,hash,"",null,"Ručná kontrola","Chýba hranica referenčných zariadení.",false);
            subject=text.Substring(cmk.Index,end.Index-cmk.Index);
        }
        if(!equipment.Success&&!test.Success&&!cmk.Success){
            var reference=ReferenceSection.Match(subject);
            if(reference.Success)subject=subject[..reference.Index];
        }
        var toolSerials=Values(ToolSerial,subject);
        var serials=cmk.Success&&toolSerials.Length>0?toolSerials:Values(SerialLabel,subject).Concat(toolSerials).Where(v=>v.Any(char.IsDigit)||assets.Any(a=>Key(a.Serial)==v)).Distinct(StringComparer.Ordinal).ToArray();var assetIds=Values(AssetLabel,subject);var serial=string.Join(", ",serials);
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
    internal static string Extract(string path,byte[] bytes,CancellationToken cancel)
    {
        var ext=Path.GetExtension(path).ToLowerInvariant();
        if(ext==".pdf"){
            using var doc=PdfDocument.Open(bytes);
            if(doc.NumberOfPages>200)throw new InvalidDataException("PDF má viac ako 200 strán.");
            var text=new StringBuilder();
            foreach(var page in doc.GetPages()){
                cancel.ThrowIfCancellationRequested();var words=page.GetWords().OrderByDescending(w=>w.BoundingBox.Bottom).ToArray();
                var rows=new List<List<UglyToad.PdfPig.Content.Word>>();
                foreach(var word in words){
                    if(rows.Count==0||Math.Abs(rows[^1][0].BoundingBox.Bottom-word.BoundingBox.Bottom)>3)
                        rows.Add(new());
                    rows[^1].Add(word);
                }
                foreach(var row in rows)text.AppendLine(string.Join(" ",row.OrderBy(w=>w.BoundingBox.Left).Select(w=>w.Text)));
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
    static async Task<string> ExtractScannedPdf(byte[] bytes,CancellationToken cancel)
    {
        using var engine=new Tesseract.TesseractEngine(Path.Combine(AppContext.BaseDirectory,"tessdata"),"eng+slk+ces+deu",Tesseract.EngineMode.LstmOnly);
        using var source=new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using(var writer=new Windows.Storage.Streams.DataWriter(source.GetOutputStreamAt(0))){writer.WriteBytes(bytes);await writer.StoreAsync();await writer.FlushAsync();writer.DetachStream().Dispose();}
        source.Seek(0);
        var pdf=await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(source);
        if(pdf.PageCount>20)throw new InvalidDataException("OCR: najviac 20 strán; vyžaduje ručnú kontrolu.");
        var text=new StringBuilder();
        for(uint i=0;i<pdf.PageCount;i++){
            cancel.ThrowIfCancellationRequested();
            using var page=pdf.GetPage(i);
            using var rendered=new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var scale=Math.Min(3.0,3000.0/Math.Max(page.Size.Width,page.Size.Height));
            await page.RenderToStreamAsync(rendered,new Windows.Data.Pdf.PdfPageRenderOptions{DestinationWidth=(uint)Math.Max(1,page.Size.Width*scale),DestinationHeight=(uint)Math.Max(1,page.Size.Height*scale)});
            rendered.Seek(0);
            using var reader=new Windows.Storage.Streams.DataReader(rendered.GetInputStreamAt(0));
            if(rendered.Size>50_000_000)throw new InvalidDataException("OCR: príliš veľký obrázok.");
            await reader.LoadAsync((uint)rendered.Size);
            var image=new byte[(int)rendered.Size];reader.ReadBytes(image);
            using var pix=Tesseract.Pix.LoadFromMemory(image);
            using var recognized=engine.Process(pix,Tesseract.PageSegMode.Auto);
            text.AppendLine(recognized.GetText());
            if(text.Length>MaxText)throw new InvalidDataException("OCR prekračuje limit textu.");
        }
        return text.ToString();
    }
    internal static BatchCandidate Inspect(string path,BatchAsset[] assets,HashSet<string> hashes,CancellationToken cancel)
    {
        string hash="";
        try{
            cancel.ThrowIfCancellationRequested();var bytes=ReadBytes(path);hash=Hash(bytes);
            if(!hashes.Add(hash))return new(path,hash,"",null,"Duplicita","Rovnaký obsah už existuje alebo je vo výbere.",false);
            return InspectBytes(path,bytes,assets,cancel);
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){return new(path,hash,"",null,"Chyba čítania",ex.Message,false);}
    }
    internal static BatchCandidate InspectBytes(string path,byte[] bytes,BatchAsset[] assets,CancellationToken cancel)
    {
        var hash=Hash(bytes);
        if(Path.GetExtension(path).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))return new(path,hash,"",null,"Ručná kontrola","Excel vyžaduje ručné potvrdenie.",false);
        bool pdf=Path.GetExtension(path).Equals(".pdf",StringComparison.OrdinalIgnoreCase);
        BatchCandidate original;
        try{original=Match(path,hash,Extract(path,bytes,cancel),assets);}
        catch(Exception ex) when(pdf&&ex is not OperationCanceledException){
            original=new(path,hash,"",null,"Ručná kontrola","Text PDF: "+ex.Message,false);
        }
        if(!pdf||(original.Automatic&&original.Dates?.Date!=null))return original;
        try{
            var recognized=Task.Run(()=>ExtractScannedPdf(bytes,cancel),cancel).GetAwaiter().GetResult();
            var candidate=Match(path,hash,recognized,assets);
            var merged=CertificateDateReader.Merge(original.Dates??new(),candidate.Dates??new());
            if(original.Asset!=null&&candidate.Asset!=null&&original.Asset!=candidate.Asset)
                return original with {Asset=null,Automatic=false,Status="OCR – konflikt",Detail="Text PDF a OCR označili rozdielne meradlá. Vyberte ručne.",Dates=merged with {Date=null}};
            var best=original.Automatic?original:candidate.Asset!=null?candidate:original;
            return best with {Automatic=original.Automatic,Status=original.Automatic?original.Status:"OCR – ručná kontrola",Dates=merged,Detail=best.Detail+" | OCR: "+merged.Detail};
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){return original with {Detail=original.Detail+" | OCR nedostupné: "+ex.Message};}
    }
    internal static void Verify()
    {
        CertificateDateReader.Verify();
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
        if(!M("Test object\nSerial number: SN-123\nReference Equipment\nSerial number: SN-1234").Automatic)throw new Exception("Heading without colon failed");
        if(!M("Serial number: SN‑123").Automatic)throw new Exception("Unicode serial separator failed");
        if(!M("Serial Number: SN-123\nMaster Equipment Used in Calibration\nSerial Number: SN-1234").Automatic)throw new Exception("Master equipment exclusion failed");
        if(M("Master Equipment Used in Calibration\nSerial Number: SN-123").Automatic)throw new Exception("Master equipment wrongly matched");
        // Exercise the packaged native OCR engine and all four language models.
        using(var image=new Bitmap(1200,240)){
            using(var graphics=Graphics.FromImage(image)){
                graphics.Clear(Color.White);
                using var fontOcr=new Font("Arial",36,FontStyle.Regular);
                graphics.DrawString("Serial number: SN-123",fontOcr,Brushes.Black,25,55);
            }
            using var png=new MemoryStream();
            image.Save(png,System.Drawing.Imaging.ImageFormat.Png);
            using var engine=new Tesseract.TesseractEngine(Path.Combine(AppContext.BaseDirectory,"tessdata"),"eng+slk+ces+deu",Tesseract.EngineMode.LstmOnly);
            using var pix=Tesseract.Pix.LoadFromMemory(png.ToArray());
            using var recognized=engine.Process(pix,Tesseract.PageSegMode.SingleLine);
            if(!M(recognized.GetText()).Automatic)throw new Exception("Packaged OCR serial recognition failed");
        }
        var fallback=Match("sample.pdf","HASH","Equipment Calibrated\nManufacturer Example\nModel Tool-1\nCalibration Values",new[]{new BatchAsset("F-1","12345","valid","Example","Tool-1")});
        if(fallback.Asset!="F-1"||fallback.Automatic)throw new Exception("Manufacturer/model fallback regression");
        var sectionAssets=new[]{new BatchAsset("TEST-A","1010111","valid"),new BatchAsset("TEST-B","1010101","valid")};
        var sectionResult=Match("sample.pdf","HASH","Equipment Calibrated\nManufacturer Example Serial Number 1010111\nModel Example\nCalibration Values\nMaster Equipment Used In Calibration\nSerial Number 1010101",sectionAssets);
        if(!sectionResult.Automatic||sectionResult.Asset!="TEST-A")throw new Exception("Calibrated equipment section regression");
        var builder=new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var page=builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        var font=builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        page.AddText("Serial number: SN-123",12,new UglyToad.PdfPig.Core.PdfPoint(50,700),font);
        page.AddText("Calibration date: 2020-06-09",12,new UglyToad.PdfPig.Core.PdfPoint(50,675),font);
        var extracted=M(Extract("test.pdf",builder.Build(),CancellationToken.None));
        if(!extracted.Automatic||extracted.Dates?.Date!=new DateOnly(2020,6,9))throw new Exception("PDF extraction/matching failed");
        // Recreate the two-page Atlas Copco layout: reference data on page one, signed test footer on page two.
        var atlasBuilder=new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var atlasFont=atlasBuilder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        var atlasFirst=atlasBuilder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        atlasFirst.AddText("Test Certificate",12,new UglyToad.PdfPig.Core.PdfPoint(50,760),atlasFont);
        atlasFirst.AddText("Certificate nr X12345",12,new UglyToad.PdfPig.Core.PdfPoint(50,735),atlasFont);
        atlasFirst.AddText("Test object: Power tool",12,new UglyToad.PdfPig.Core.PdfPoint(50,700),atlasFont);
        atlasFirst.AddText("Serial number: SN-123",12,new UglyToad.PdfPig.Core.PdfPoint(50,675),atlasFont);
        atlasFirst.AddText("Reference Equipment",12,new UglyToad.PdfPig.Core.PdfPoint(50,600),atlasFont);
        atlasFirst.AddText("Serial number: SN-1234",12,new UglyToad.PdfPig.Core.PdfPoint(50,575),atlasFont);
        atlasFirst.AddText("Date of test: 2024-08-02",12,new UglyToad.PdfPig.Core.PdfPoint(50,550),atlasFont);
        var atlasSecond=atlasBuilder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        atlasSecond.AddText("This document certifies that the tool has been tested",12,new UglyToad.PdfPig.Core.PdfPoint(50,220),atlasFont);
        atlasSecond.AddText("and fully conforms to the test requirements.",12,new UglyToad.PdfPig.Core.PdfPoint(50,200),atlasFont);
        atlasSecond.AddText("Date of test:",12,new UglyToad.PdfPig.Core.PdfPoint(310,125),atlasFont);
        atlasSecond.AddText("2025-10-28",12,new UglyToad.PdfPig.Core.PdfPoint(440,125),atlasFont);
        atlasSecond.AddText("Responsible person:",12,new UglyToad.PdfPig.Core.PdfPoint(310,100),atlasFont);
        var atlas=M(Extract("atlas.pdf",atlasBuilder.Build(),CancellationToken.None));
        if(!atlas.Automatic||atlas.Asset!="A-1"||atlas.CertificateNumber!="X12345"||atlas.Dates?.Date!=new DateOnly(2025,10,28))
            throw new Exception("Atlas Copco two-page PDF extraction failed");
    }
}

