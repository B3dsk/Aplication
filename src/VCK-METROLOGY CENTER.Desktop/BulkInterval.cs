using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;

internal static partial class LocalRecords
{
    internal sealed record BulkIntervalTarget(string Asset,string Manufacturer,string Name,string Serial,string Department,bool Retired,ProfileVersion Before)
    {
        public override string ToString()=>$"{Asset}   |   {Manufacturer}   |   {Name}   |   {Before.Values.Interval?.ToString()??"neurčený"} mes.   |   {Department}"+(Retired?"   [Vyradené]":"");
    }

    // Case, spaces and punctuation in manufacturer names do not affect matching.
    static string ManufacturerKey(string value)=>new string(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    internal static bool MatchesManufacturer(string manufacturer,string filter,bool exact=false)
    {
        var key=ManufacturerKey(filter);
        return key.Length>0&&(exact?string.Equals(manufacturer.Trim(),filter.Trim(),StringComparison.OrdinalIgnoreCase):ManufacturerKey(manufacturer).Contains(key,StringComparison.Ordinal));
    }

    internal static BulkIntervalTarget[] BulkIntervalCandidates(string path)
    {
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction(deferred:true);
        var rows=new List<(string Asset,string Maker,string Name,string Serial,string Department,bool Retired)>();
        using(var c=Cmd(db,tx,"""
            SELECT i.asset_id,i.manufacturer,i.name,coalesce(i.serial,''),d.name,i.metrological_state
            FROM instrument i JOIN department d ON d.id=i.department_id ORDER BY i.asset_id
            """))
        using(var reader=c.ExecuteReader())
            while(reader.Read())rows.Add((reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetString(5)=="retired"));
        return rows.Select(i=>new BulkIntervalTarget(i.Asset,i.Maker,i.Name,i.Serial,i.Department,i.Retired,ReadProfile(db,tx,i.Asset))).ToArray();
    }

    internal static int SaveBulkInterval(string path,string manufacturer,int months,BulkIntervalTarget[] selected,bool exact=false)
    {
        if(months is <1 or >1200)throw new InvalidDataException("Interval musí byť 1 až 1200 mesiacov.");
        if(ManufacturerKey(manufacturer).Length==0||selected.Length==0)throw new InvalidDataException("Vyberte výrobcu a meradlá.");
        if(selected.Select(x=>x.Asset).Distinct(StringComparer.Ordinal).Count()!=selected.Length)
            throw new InvalidDataException("Výber obsahuje duplicity.");
        Ensure(path);using var db=Open(path);using var tx=db.BeginTransaction();
        int updated=0;
        foreach(var item in selected){
            var identity=Identify(db,tx,item.Asset);
            var before=ReadProfile(db,tx,item.Asset);
            var retired=Convert.ToString(Scalar(db,tx,"SELECT metrological_state FROM instrument WHERE asset_id=$a",("$a",item.Asset)))=="retired";
            if(identity.Serial!=item.Serial||identity.Department!=item.Department||before!=item.Before||retired!=item.Retired||
                !MatchesManufacturer(before.Values.Maker,manufacturer,exact))
                throw new InvalidOperationException("Meradlo "+item.Asset+" sa zmenilo. Hromadná úprava nebola uložená; načítajte nový výber.");
            if(before.Values.Interval==months)continue;
            var edit=new Edit(before,before.Values with{Interval=months});
            ApplyEdit(db,tx,item.Asset,edit,false);
            Track(db,tx,new Change(identity,edit),false);
            updated++;
        }
        tx.Commit();return updated;
    }

    static void VerifyBulkInterval(string dir,InstrumentInput input)
    {
        var a=Path.Combine(dir,"bulk-a.db");var b=Path.Combine(dir,"bulk-b.db");var folder=Path.Combine(dir,"bulk-sync");
        foreach(var path in new[]{a,b}){
            AddInstrument(path,input with{Asset="ATLAS-1",Maker="Atlas Copco",Interval=6});
            AddInstrument(path,input with{Asset="ATLAS-2",Maker="ATLAS-COPCO BLM",Interval=24});
            AddInstrument(path,input with{Asset="ATLAS-3",Maker="AtlasCopco",Interval=12});
            AddInstrument(path,input with{Asset="ATLAS-4",Maker="Atlas Copco",Mode="none",Interval=null});
            AddInstrument(path,input with{Asset="RETIRED",Maker="Atlas Copco",Interval=24});
            AddInstrument(path,input with{Asset="OTHER",Maker="Other company",Interval=6});
            using var db=Open(path);using var tx=db.BeginTransaction();
            Exec(db,tx,"UPDATE instrument SET model=NULL WHERE asset_id='ATLAS-1'");
            Exec(db,tx,"UPDATE instrument SET metrological_state='retired' WHERE asset_id='RETIRED'");
            tx.Commit();
        }
        var date=DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        AddCalibration(a,new("ATLAS-1",date,"Lab","internal","Vyhovuje","BULK-CERT"));
        SaveManualReview(a,"ATLAS-1",GetFullProfile(a,"ATLAS-1"),null,"approved","Kontrola");
        if(SyncChanges(a,folder,"admin","")!=default||SyncChanges(b,folder,"workshop","")!=new ExchangeResult(2,0,0))
            throw new Exception("Bulk interval fixture sync failed.");
        BulkIntervalTarget[] Pick()=>BulkIntervalCandidates(a).Where(x=>MatchesManufacturer(x.Manufacturer,"atlas copco")&&!x.Retired).ToArray();
        var selected=Pick();
        if(selected.Length!=4||!MatchesManufacturer("AtlasCopco","Atlas Copco")||MatchesManufacturer("Other company","Atlas Copco")||MatchesManufacturer("Atlas Copco",""))
            throw new Exception("Bulk manufacturer selection failed.");
        if(!MatchesManufacturer(" atlas copco ","Atlas Copco",true)||MatchesManufacturer("ATLAS-COPCO BLM","Atlas Copco",true))
            throw new Exception("Exact manufacturer selection failed.");
        bool wrongMaker=false;try{SaveBulkInterval(a,"Atlas Copco",12,selected,true);}catch(InvalidOperationException){wrongMaker=true;}
        if(!wrongMaker||GetProfile(a,"ATLAS-1").Values.Interval!=6)throw new Exception("Exact manufacturer selection did not roll back.");
        // A stale row later in a batch must roll back earlier edits too.
        var old=GetProfile(a,"ATLAS-2");SaveProfile(a,"ATLAS-2",old,old.Values with{Owner="Nový pracovník"});
        bool stale=false;try{SaveBulkInterval(a,"Atlas Copco",12,selected);}catch(InvalidOperationException){stale=true;}
        if(!stale||GetProfile(a,"ATLAS-1").Values.Interval!=6)throw new Exception("Bulk stale selection did not roll back.");
        if(SaveBulkInterval(a,"Atlas Copco",12,Pick())!=3||SaveBulkInterval(a,"Atlas Copco",12,Pick())!=0)
            throw new Exception("Bulk interval count or idempotency failed.");
        if(SyncChanges(a,folder,"admin","")!=default||SyncChanges(b,folder,"workshop","")!=new ExchangeResult(4,0,0))
            throw new Exception("Bulk interval edits failed to synchronize.");
        foreach(var path in new[]{a,b}){
            foreach(var asset in new[]{"ATLAS-1","ATLAS-2","ATLAS-3","ATLAS-4"})
                if(GetProfile(path,asset).Values.Interval!=12)throw new Exception("Missing bulk interval: "+asset);
            if(GetProfile(path,"OTHER").Values.Interval!=6||GetProfile(path,"RETIRED").Values.Interval!=24||GetReviewValue(path,"ATLAS-1")!="approved")
                throw new Exception("Bulk interval changed an unselected item or approval.");
            using var db=Open(path);using var tx=db.BeginTransaction();
            if(Scalar(db,tx,"SELECT model FROM instrument WHERE asset_id='ATLAS-1'") is not DBNull||
                Convert.ToString(Scalar(db,tx,"SELECT last_calibration FROM instrument WHERE asset_id='ATLAS-1'"))!=date.ToString("yyyy-MM-dd"))
                throw new Exception("Bulk interval changed a non-interval column.");
            if(Convert.ToInt32(Scalar(db,tx,"SELECT count(*) FROM audit_log WHERE entity_type='instrument' AND entity_key='ATLAS-1' AND action IN ('edit','sync-edit')"))!=1)
                throw new Exception("Bulk interval audit missing or duplicate.");
        }
    }
}

internal sealed partial class MainWindow
{
    sealed record BulkMaker(string Label,string Filter,bool Exact){public override string ToString()=>Label;}
    async Task EditBulkInterval()
    {
        RequireAdmin();CheckDataIdle();
        var path=Database;
        if(!File.Exists(path))throw new InvalidOperationException("Najprv načítajte evidenciu meradiel.");
        var candidates=LocalRecords.BulkIntervalCandidates(path);
        using var form=new Form{Text="Hromadná úprava kalibračného intervalu",StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(850,560),MinimumSize=new Size(660,470),AutoScaleMode=AutoScaleMode.Dpi,Font=Font};
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(14)};
        for(int i=0;i<5;i++)layout.RowStyles.Add(i==2?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        form.Controls.Add(layout);
        var filters=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};
        var manufacturer=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=280,AccessibleName="Výrobca"};
        manufacturer.Items.Add(new BulkMaker("— Vyberte výrobcu —","",true));
        if(candidates.Any(x=>LocalRecords.MatchesManufacturer(x.Manufacturer,"Atlas Copco")))
            manufacturer.Items.Add(new BulkMaker("Atlas Copco (všetky varianty)","Atlas Copco",false));
        foreach(var maker in candidates.Select(x=>x.Manufacturer.Trim()).Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase))
            manufacturer.Items.Add(new BulkMaker(maker,maker,true));
        manufacturer.SelectedIndex=0;
        BulkMaker Chosen()=>(BulkMaker)manufacturer.SelectedItem!;
        var interval=new NumericUpDown{Minimum=1,Maximum=1200,Value=12,Width=90,AccessibleName="Interval v mesiacoch"};
        filters.Controls.AddRange([new Label{Text="Výrobca:",AutoSize=true,Margin=new Padding(0,7,5,0)},manufacturer,new Label{Text="Nový interval (mesiace):",AutoSize=true,Margin=new Padding(10,7,5,0)},interval]);
        layout.Controls.Add(filters);
        var caption=new Label{AutoSize=true,Dock=DockStyle.Fill};
        layout.Controls.Add(caption);
        var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true,IntegralHeight=false};
        layout.Controls.Add(list);
        var options=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
        var selectAll=new Button{Text="Označiť nevyradené",AutoSize=true};
        var clear=new Button{Text="Zrušiť výber",AutoSize=true};
        options.Controls.AddRange([selectAll,clear]);layout.Controls.Add(options);
        var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
        var save=new Button{Text="Uložiť interval",AutoSize=true};
        var cancel=new Button{Text="Zrušiť",AutoSize=true,DialogResult=DialogResult.Cancel};
        actions.Controls.AddRange([cancel,save]);layout.Controls.Add(actions);
        form.CancelButton=cancel;
        int matched=0,same=0,retired=0;bool rebuilding=false;
        void Status(int count){
            caption.Text=$"Nájdené: {matched} | Už majú interval {(int)interval.Value} mes.: {same} | Vyradené na zmenu: {retired} | Vybrané: {count}\r\nZmení sa iba interval. Vyradené meradlá označte ručne, ak ich chcete zahrnúť.";
            save.Enabled=count>0;
        }
        void Rebuild(){
            rebuilding=true;
            var maker=Chosen();var matches=candidates.Where(x=>LocalRecords.MatchesManufacturer(x.Manufacturer,maker.Filter,maker.Exact)).ToArray();
            matched=matches.Length;same=matches.Count(x=>x.Before.Values.Interval==(int)interval.Value);
            var changed=matches.Where(x=>x.Before.Values.Interval!=(int)interval.Value).ToArray();
            retired=changed.Count(x=>x.Retired);
            list.BeginUpdate();list.Items.Clear();
            foreach(var item in changed)list.Items.Add(item,false);
            list.EndUpdate();rebuilding=false;Status(list.CheckedItems.Count);
        }
        list.ItemCheck+=(_,e)=>{if(!rebuilding)Status(list.CheckedItems.Count+(e.NewValue==CheckState.Checked?1:0)-(e.CurrentValue==CheckState.Checked?1:0));};
        manufacturer.SelectedIndexChanged+=(_,_)=>Rebuild();interval.ValueChanged+=(_,_)=>Rebuild();
        selectAll.Click+=(_,_)=>{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,!((LocalRecords.BulkIntervalTarget)list.Items[i]).Retired);};
        clear.Click+=(_,_)=>{for(int i=0;i<list.Items.Count;i++)list.SetItemChecked(i,false);};
        LocalRecords.BulkIntervalTarget[] selected=[];string filter="";bool exact=true;int months=12;
        save.Click+=(_,_)=>{
            selected=list.CheckedItems.Cast<LocalRecords.BulkIntervalTarget>().ToArray();var maker=Chosen();filter=maker.Filter;exact=maker.Exact;months=(int)interval.Value;
            if(selected.Length==0)return;
            if(UiLanguage.Message(form,$"Nastaviť interval {months} mesiacov pre {selected.Length} vybraných meradiel výrobcu „{maker.Label}“? Dátum poslednej kalibrácie, vyhodnotenie a certifikáty zostanú nezmenené.","Hromadná úprava",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                form.DialogResult=DialogResult.OK;
        };
        Rebuild();UiLanguage.Apply(form);
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        RequireAdmin();CheckDataIdle();
        if(Database!=path)throw new InvalidOperationException("Databáza sa zmenila; vytvorte nový výber.");
        int updated=0;
        await AfterWrite(()=>updated=LocalRecords.SaveBulkInterval(path,filter,months,selected,exact));
        UiLanguage.Message(this,$"Interval nastavený na {months} mesiacov pre {updated} meradiel. Stav prenosu na ďalšie PC skontrolujte v synchronizácii.","Hromadná úprava");
    }
}
