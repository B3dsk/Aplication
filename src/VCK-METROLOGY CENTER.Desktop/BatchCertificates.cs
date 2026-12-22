namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    async Task BatchCertificates()
    {
        RequireWrite();
        if(!File.Exists(Database))throw new InvalidOperationException("Najprv pridajte meradlo.");
        if(mirrorWorking||mailWorking)throw new InvalidOperationException("Najprv dokončite operáciu.");
        using var pick=new OpenFileDialog{Multiselect=true,CheckFileExists=true,Filter=UiLanguage.T("Podporované súbory")+"|*.pdf;*.txt;*.docx;*.xlsx;*.png;*.jpg;*.jpeg",Title=UiLanguage.T("Vyberte dokumenty na hromadné priradenie")};
        if(pick.ShowDialog(this)!=DialogResult.OK)return;
        if(pick.FileNames.Length>CertificateMatcher.MaximumFiles)throw new InvalidDataException("Vyberte najviac 100 súborov naraz.");
        var db=Database;var directory=DataDirectory;var mirror=Mirror;
        var shared=string.IsNullOrWhiteSpace(syncFolder)?null:RequireSyncFolder();
        busy=true;surface.Enabled=false;tools.Enabled=false;
        try{
            var assets=await Task.Run(()=>LocalRecords.BatchAssets(db));
            if(assets.Length==0)throw new InvalidOperationException("Najprv pridajte meradlo.");
            var known=await Task.Run(()=>LocalRecords.BatchHashes(db));
            var candidates=new List<BatchCandidate>();
            using var cancel=new CancellationTokenSource();
            using(var progress=new Form{Text=UiLanguage.T("Analýza dokumentov"),StartPosition=FormStartPosition.CenterParent,Width=620,Height=180,ControlBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}){
                var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12),WrapContents=false};
                var label=new Label{AutoSize=true,MaximumSize=new Size(570,0),Text="0 / "+pick.FileNames.Length};
                var bar=new ProgressBar{Width=560,Maximum=pick.FileNames.Length};var stop=new Button{Text=UiLanguage.T("Zrušiť"),AutoSize=true};
                stop.Click+=(s,e)=>{cancel.Cancel();stop.Enabled=false;};panel.Controls.Add(label);panel.Controls.Add(bar);panel.Controls.Add(stop);progress.Controls.Add(panel);
                Exception? error=null;
                bool finished=false;progress.FormClosing+=(s,e)=>{if(!finished){e.Cancel=true;cancel.Cancel();}};
                progress.Shown+=async(s,e)=>{
                    try{
                        for(int i=0;i<pick.FileNames.Length;i++){
                            cancel.Token.ThrowIfCancellationRequested();var file=pick.FileNames[i];
                            label.Text=(i+1)+" / "+pick.FileNames.Length+" · "+Path.GetFileName(file);
                            candidates.Add(await Task.Run(()=>CertificateMatcher.Inspect(file,assets,known,cancel.Token)));
                            bar.Value=i+1;
                        }
                    }catch(OperationCanceledException){}catch(Exception ex){error=ex;}
                    finally{finished=true;progress.Close();}
                };
                progress.ShowDialog(this);
                if(error!=null)throw error;
            }
            if(cancel.IsCancellationRequested)return;
            using var review=new Form{Text=UiLanguage.T("Hromadné priradenie certifikátov"),StartPosition=FormStartPosition.CenterParent,Width=1200,Height=740,MinimumSize=new Size(760,450),Font=BodyFont};
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note=new Label{AutoSize=true,MaximumSize=new Size(1050,0),Text=UiLanguage.T("Skontrolujte návrhy a dátumy. Označte Zapísať dátum iba po overení PDF. Neurčený výsledok vyžaduje kontrolu; interval zostáva nezmenený.")};
            var view=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,EditMode=DataGridViewEditMode.EditOnEnter};
            StyleGrid(view,BodyFont);
            view.Columns.Add(new DataGridViewCheckBoxColumn{Name="use",HeaderText=UiLanguage.T("Uložiť"),Width=65,SortMode=DataGridViewColumnSortMode.NotSortable});
            void Col(string name,string title,int width)=>view.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=UiLanguage.T(title),ReadOnly=true,Width=width,SortMode=DataGridViewColumnSortMode.NotSortable});
            Col("file","Súbor",180);Col("serial","Sériové číslo",150);Col("certificate","Číslo certifikátu",200);
            var choices=assets.Where(a=>a.State!="retired").Select(a=>a.Id).OrderBy(a=>a).Prepend("").ToArray();
            var assetCol=new DataGridViewComboBoxColumn{Name="asset",HeaderText=UiLanguage.T("ID meradla"),Width=150,FlatStyle=FlatStyle.Flat,SortMode=DataGridViewColumnSortMode.NotSortable};assetCol.Items.AddRange(choices.Cast<object>().ToArray());view.Columns.Add(assetCol);
            AddCertificateDateColumns(view);Col("status","Stav",150);Col("detail","Detail",260);
            foreach(var item in candidates){
                var cells=new object[]{item.Automatic,Path.GetFileName(item.Path),item.Serial,item.CertificateNumber,item.Asset??""}
                    .Concat(CertificateDateCells(item,item.Automatic&&item.Dates?.Date!=null&&string.IsNullOrEmpty(item.Dates.Detail)&&Path.GetExtension(item.Path).Equals(".pdf",StringComparison.OrdinalIgnoreCase))).Concat(new object[]{UiLanguage.T(item.Status),UiLanguage.T(item.Detail)+" | "+item.Dates?.Detail}).ToArray();
                var index=view.Rows.Add(cells);
                if(item.Status is "Duplicita" or "Chyba čítania"){view.Rows[index].ReadOnly=true;view.Rows[index].DefaultCellStyle.ForeColor=Muted;}
            }
            view.DataError+=(s,e)=>{e.ThrowException=false;e.Cancel=true;};
            view.CurrentCellDirtyStateChanged+=(s,e)=>{if(view.IsCurrentCellDirty)view.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};
            var preview=new Button{Text=UiLanguage.T("Náhľad PDF v aplikácii"),AutoSize=true};
            preview.Click+=async(s,e)=>{
                if(view.CurrentRow==null)return;var item=candidates[view.CurrentRow.Index];
                try{if(!Path.GetExtension(item.Path).Equals(".pdf",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Náhľad podporuje PDF.");var bytes=CertificateMatcher.ReadBytes(item.Path);if(CertificateMatcher.Hash(bytes)!=item.Hash)throw new InvalidDataException("Súbor sa zmenil.");await CertificatePreview.ShowAsync(review,Path.GetFileName(item.Path),bytes);}
                catch(Exception ex){UiLanguage.Message(review,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            };
            var save=new Button{Text=UiLanguage.T("Uložiť vybrané dokumenty"),AutoSize=true};
            var exit=new Button{Text=UiLanguage.T("Zrušiť"),AutoSize=true,DialogResult=DialogResult.Cancel};
            var selected=new List<(BatchCandidate Item,string Asset,CalibrationInput? Input)>();
            save.Click+=(s,e)=>{
                view.EndEdit();selected.Clear();
                foreach(DataGridViewRow row in view.Rows){
                    if(row.Cells["use"].Value is not true)continue;
                    var item=candidates[row.Index];var asset=Convert.ToString(row.Cells["asset"].Value)??"";
                    if(item.Status is "Duplicita" or "Chyba čítania"||string.IsNullOrEmpty(asset)){UiLanguage.Message(review,"Vyberte platné meradlo pre každý označený dokument.","VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
                    try{
                        if(row.Cells["applyDate"].Value is true&&item.Asset!=null&&item.Asset!=asset)
                            throw new InvalidDataException("PDF označuje iné meradlo. Dátum nepriraďujte k nesúhlasiacemu ID.");
                        selected.Add((item,asset,GridCertificateInput(db,asset,item,row)));
                    }
                    catch(Exception ex){MessageBox.Show(review,ex.Message,"VCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
                }
                if(selected.Count==0){UiLanguage.Message(review,"Nie sú vybrané dokumenty.","VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
                if(selected.Any(x=>x.Input!=null)&&!ConfirmCertificateReview(review))return;
                review.DialogResult=DialogResult.OK;
            };
            buttons.Controls.Add(preview);buttons.Controls.Add(save);buttons.Controls.Add(exit);
            layout.Controls.Add(note,0,0);layout.Controls.Add(view,0,1);layout.Controls.Add(buttons,0,2);review.Controls.Add(layout);
            review.CancelButton=exit;
            if(review.ShowDialog(this)!=DialogResult.OK)return;
            RequireWrite();
            var report=await Task.Run(()=>{
                var rows=new List<string>();int stored=0;
                foreach(var (item,asset,input) in selected){
                    try{
                        var bytes=CertificateMatcher.ReadBytes(item.Path);
                        if(CertificateMatcher.Hash(bytes)!=item.Hash)throw new InvalidDataException("Súbor sa zmenil.");
                        bool auto=item.Automatic&&item.Asset==asset;
                        LocalRecords.AttachBatch(db,asset,item,bytes,auto,input);stored++;
                        try{if(shared!=null)ArchiveSharedCertificate(shared,db,asset,item,bytes);else LocalCertificateFiles.SaveBytes(directory,asset,Path.GetFileName(item.Path),bytes);}
                        catch(Exception ex){rows.Add(Path.GetFileName(item.Path)+" – "+UiLanguage.T("Uložené v DB; kópia v priečinku zlyhala.")+" "+ex.Message);continue;}
                        rows.Add(Path.GetFileName(item.Path)+" → "+asset);
                    }catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteExtendedErrorCode==2067&&ex.Message.Contains("local_attachment.instrument_id, local_attachment.sha256",StringComparison.Ordinal)){
                        rows.Add(Path.GetFileName(item.Path)+" – "+UiLanguage.T("Dokument je už priradený k tomuto meradlu. Duplicita preskočená."));
                    }catch(Exception ex){rows.Add(Path.GetFileName(item.Path)+" – "+UiLanguage.T(ex.Message));}
                }
                if(stored>0)try{LocalRecords.Sync(db,mirror);}catch{rows.Add(UiLanguage.T("Excel čaká na synchronizáciu – ďalší pokus automaticky."));}
                return (stored,rows);
            });
            using var result=new Form{Text=UiLanguage.T("Výsledok hromadného importu"),StartPosition=FormStartPosition.CenterParent,Width=900,Height=550};
            var summary=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,Text=report.stored+" / "+selected.Count+" "+UiLanguage.T("uložených dokumentov")+"\r\n\r\n"+string.Join("\r\n",report.rows)};
            result.Controls.Add(summary);result.ShowDialog(this);
        }finally{busy=false;surface.Enabled=true;tools.Enabled=true;Navigate("Certifikáty");}
        if(!string.IsNullOrWhiteSpace(syncFolder))await RunSyncCycle();
    }
    static void ArchiveSharedCertificate(string rootFolder,string dbPath,string asset,BatchCandidate item,byte[] bytes)
    {
        static string Segment(string value)
        {
            var clean=new string(value.Select(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_'?c:'_').ToArray()).Trim('_');
            if(clean.Length>48)clean=clean[..48];
            return "v_"+(clean.Length==0?"Unknown":clean);
        }
        using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=dbPath,Mode=Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly}.ToString());
        db.Open();using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT coalesce(manufacturer,''),coalesce(serial,'') FROM instrument WHERE asset_id=$asset";
        cmd.Parameters.AddWithValue("$asset",asset);
        using var reader=cmd.ExecuteReader();
        if(!reader.Read())throw new InvalidDataException("Meradlo neexistuje.");
        var folder=Path.Combine(rootFolder,"Certificates",Segment(reader.GetString(0)),Segment(asset)+"_"+Segment(reader.GetString(1)),DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var target=Path.Combine(folder,DateTime.UtcNow.ToString("yyyy-MM-dd")+"_"+Segment(Path.GetFileNameWithoutExtension(item.Path))+"_"+hash+Path.GetExtension(item.Path).ToLowerInvariant());
        if(File.Exists(target)){
            if(!System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(target)).AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(bytes)))throw new IOException("Konflikt dokumentu.");
            return;
        }
        var temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,bytes);File.Move(temp,target,false);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

