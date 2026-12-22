namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static readonly string[] CertificateResults=["Neurčený","Vyhovuje","Vyhovuje s obmedzením","Nevyhovuje"];

    static void AddCertificateDateColumns(DataGridView view)
    {
        view.Columns.Add(new DataGridViewCheckBoxColumn{Name="applyDate",HeaderText="Zapísať dátum",Width=85,SortMode=DataGridViewColumnSortMode.NotSortable});
        view.Columns.Add(new DataGridViewTextBoxColumn{Name="date",HeaderText="Dátum kalibrácie",Width=110,SortMode=DataGridViewColumnSortMode.NotSortable});
        view.Columns.Add(new DataGridViewTextBoxColumn{Name="due",HeaderText="Termín z PDF",ReadOnly=true,Width=110,SortMode=DataGridViewColumnSortMode.NotSortable});
        view.Columns.Add(new DataGridViewTextBoxColumn{Name="performer",HeaderText="Vykonal / dodávateľ",Width=180,SortMode=DataGridViewColumnSortMode.NotSortable});
        var result=new DataGridViewComboBoxColumn{Name="result",HeaderText="Výsledok",Width=150,FlatStyle=FlatStyle.Flat,SortMode=DataGridViewColumnSortMode.NotSortable};
        result.Items.AddRange(CertificateResults.Cast<object>().ToArray());view.Columns.Add(result);
    }
    static object[] CertificateDateCells(BatchCandidate item,bool apply)
    {
        var dates=item.Dates??new();
        return [apply,CertificateDateReader.Display(dates.Date),CertificateDateReader.Display(dates.Due),dates.Performer,dates.Result==""?"Neurčený":dates.Result];
    }
    static CalibrationInput ConfirmedCertificateInput(string db,string asset,BatchCandidate item,string dateText,string performer,string result)
    {
        if(!Path.GetExtension(item.Path).Equals(".pdf",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Dátum možno priradiť iba PDF certifikátu.");
        if(!CertificateDateReader.TryDate(dateText,out var date)||date>DateOnly.FromDateTime(DateTime.Today))throw new InvalidDataException("Zadajte platný dátum kalibrácie (DD.MM.RRRR).");
        if(!CertificateResults.Contains(result))throw new InvalidDataException("Vyberte výsledok kalibrácie.");
        var number=string.IsNullOrWhiteSpace(item.CertificateNumber)?"PDF-"+item.Hash:item.CertificateNumber;
        var due=item.Dates?.Due;
        return new(asset,date,string.IsNullOrWhiteSpace(performer)?"Nezadaný":performer.Trim(),LocalRecords.CertificateMode(db,asset),result,number,true,due>date?due:null);
    }
    static CalibrationInput? GridCertificateInput(string db,string asset,BatchCandidate item,DataGridViewRow row)
    {
        if(row.Cells["applyDate"].Value is not true)return null;
        return ConfirmedCertificateInput(db,asset,item,Convert.ToString(row.Cells["date"].Value)??"",Convert.ToString(row.Cells["performer"].Value)??"",Convert.ToString(row.Cells["result"].Value)??"Neurčený");
    }
    static bool ConfirmCertificateReview(IWin32Window owner)=>MessageBox.Show(owner,
        "Potvrdzujete dátumy a vybrané výsledky z PDF? Starší dátum neprepíše novší. Neurčený výsledok pri novšom dátume označí meradlo na kontrolu; interval sa nemení.",
        "VCK-MC – údaje z certifikátov",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;

    async Task BackfillCertificateDates(string? filter)
    {
        RequireWrite();
        if(busy||mirrorWorking||mailWorking)throw new InvalidOperationException("Najprv dokončite operáciu.");
        var db=Database;var mirror=Mirror;
        var files=LocalRecords.UnlinkedCertificates(db,filter);
        if(files.Length==0){MessageBox.Show(this,"Nie sú dostupné nepriradené PDF certifikáty.","VCK-MC");return;}
        busy=true;surface.Enabled=false;tools.Enabled=false;
        try{
            var assets=await Task.Run(()=>LocalRecords.BatchAssets(db));
            var candidates=new List<(LocalRecords.StoredCertificate File,BatchCandidate Item)>();
            using var cancel=new CancellationTokenSource();
            using(var progress=new Form{Text="Spätné čítanie dátumov PDF",StartPosition=FormStartPosition.CenterParent,Width=640,Height=175,ControlBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}){
                var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12),WrapContents=false};
                var label=new Label{AutoSize=true,MaximumSize=new Size(585,0),Text="0 / "+files.Length};
                var bar=new ProgressBar{Width=575,Maximum=files.Length};var stop=new Button{Text="Zrušiť",AutoSize=true};
                stop.Click+=(s,e)=>{cancel.Cancel();stop.Enabled=false;};panel.Controls.Add(label);panel.Controls.Add(bar);panel.Controls.Add(stop);progress.Controls.Add(panel);
                bool finished=false;progress.FormClosing+=(s,e)=>{if(!finished){e.Cancel=true;cancel.Cancel();}};
                progress.Shown+=async(s,e)=>{
                    try{
                        for(int i=0;i<files.Length;i++){
                            cancel.Token.ThrowIfCancellationRequested();
                            var file=files[i];label.Text=(i+1)+" / "+files.Length+" · "+file.Name;
                            BatchCandidate candidate;
                            try{
                                candidate=await Task.Run(()=>{
                                    var pdf=LocalRecords.ReadAttachment(db,file.Id);
                                    if(CertificateMatcher.Hash(pdf.Bytes)!=file.Hash)throw new InvalidDataException("Súbor sa zmenil.");
                                    return CertificateMatcher.InspectBytes(file.Name,pdf.Bytes,assets,cancel.Token);
                                },cancel.Token);
                            }catch(Exception ex) when(ex is not OperationCanceledException){candidate=new(file.Name,file.Hash,"",null,"Chyba čítania",ex.Message,false);}
                            candidates.Add((file,candidate));bar.Value=i+1;
                        }
                    }catch(OperationCanceledException){}
                    finally{finished=true;progress.Close();}
                };
                progress.ShowDialog(this);
            }
            if(cancel.IsCancellationRequested)return;
            using var review=new Form{Text="Spätne doplniť dátumy kalibrácie z PDF",StartPosition=FormStartPosition.CenterParent,Width=1420,Height=740,MinimumSize=new Size(760,450),Font=BodyFont};
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(12)};
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var note=new Label{AutoSize=true,MaximumSize=new Size(1200,0),Text="Skontrolujte dátum a meradlo. Potvrdené PDF sa priradí ku kalibračnému záznamu. Staré údaje zostanú v histórii, interval sa nemení. Pri nejasnom dátume alebo OCR zaškrtnite až po kontrole."};
            var view=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,EditMode=DataGridViewEditMode.EditOnEnter};
            StyleGrid(view,BodyFont);
            void Col(string name,string title,int width)=>view.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=title,ReadOnly=true,Width=width,SortMode=DataGridViewColumnSortMode.NotSortable});
            Col("asset","ID meradla",130);Col("file","Súbor",190);Col("last","Aktuálny dátum",110);Col("serial","Rozpoznané S/N",130);AddCertificateDateColumns(view);Col("detail","Kontrola",280);
            foreach(var (file,item) in candidates){
                bool safe=item.Automatic&&item.Asset==file.Asset&&item.Dates?.Date!=null&&string.IsNullOrEmpty(item.Dates.Detail);
                var detail=item.Status+" | "+item.Detail+" | "+item.Dates?.Detail;
                if(item.Asset!=null&&item.Asset!=file.Asset)detail="POZOR: PDF označuje iné meradlo: "+item.Asset+" | "+detail;
                var cells=new object[]{file.Asset,file.Name,file.Last,item.Serial}.Concat(CertificateDateCells(item,safe)).Append(detail).ToArray();
                var index=view.Rows.Add(cells);
                if(item.Status=="Chyba čítania"||(item.Asset!=null&&item.Asset!=file.Asset))view.Rows[index].ReadOnly=true;
            }
            view.DataError+=(s,e)=>{e.ThrowException=false;e.Cancel=true;};
            view.CurrentCellDirtyStateChanged+=(s,e)=>{if(view.IsCurrentCellDirty)view.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};
            var preview=new Button{Text="Náhľad PDF",AutoSize=true};
            preview.Click+=async(s,e)=>{
                if(view.CurrentRow==null)return;
                try{var file=candidates[view.CurrentRow.Index].File;var pdf=LocalRecords.ReadAttachment(db,file.Id);await CertificatePreview.ShowAsync(review,pdf.Name,pdf.Bytes);}
                catch(Exception ex){MessageBox.Show(review,ex.Message,"VCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            };
            var save=new Button{Text="Potvrdiť a doplniť vybrané dátumy",AutoSize=true};
            var exit=new Button{Text="Zrušiť",AutoSize=true,DialogResult=DialogResult.Cancel};
            var selected=new List<(LocalRecords.StoredCertificate File,BatchCandidate Item,CalibrationInput Input)>();
            save.Click+=(s,e)=>{
                view.EndEdit();selected.Clear();
                try{
                    foreach(DataGridViewRow row in view.Rows){
                        if(row.ReadOnly||row.Cells["applyDate"].Value is not true)continue;
                        var (file,item)=candidates[row.Index];var input=GridCertificateInput(db,file.Asset,item,row);
                        if(input!=null)selected.Add((file,item,input));
                    }
                    if(selected.Count==0)throw new InvalidOperationException("Nie sú označené žiadne dátumy.");
                    if(ConfirmCertificateReview(review))review.DialogResult=DialogResult.OK;
                }catch(Exception ex){MessageBox.Show(review,ex.Message,"VCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            };
            buttons.Controls.Add(preview);buttons.Controls.Add(save);buttons.Controls.Add(exit);
            layout.Controls.Add(note,0,0);layout.Controls.Add(view,0,1);layout.Controls.Add(buttons,0,2);review.Controls.Add(layout);review.CancelButton=exit;
            if(review.ShowDialog(this)!=DialogResult.OK)return;
            RequireWrite();
            var report=await Task.Run(()=>{
                int saved=0;var messages=new List<string>();
                foreach(var (file,item,input) in selected){
                    try{LocalRecords.ConfirmStoredCertificate(db,file,item,input);saved++;}
                    catch(Exception ex){messages.Add(file.Asset+" | "+file.Name+": "+ex.Message);}
                }
                if(saved>0)try{LocalRecords.Sync(db,mirror);}catch(Exception ex){messages.Add("Excel čaká na synchronizáciu: "+ex.Message);}
                return (saved,messages);
            });
            MessageBox.Show(this,$"Doplnené: {report.saved} / {selected.Count}"+(report.messages.Count==0?"":"\n\n"+string.Join("\n",report.messages.Take(20))),"VCK-MC");
        }finally{busy=false;surface.Enabled=true;tools.Enabled=true;certificateAssetFilter=filter;Navigate("Certifikáty");}
        if(!string.IsNullOrWhiteSpace(syncFolder))await RunSyncCycle();
    }
}
