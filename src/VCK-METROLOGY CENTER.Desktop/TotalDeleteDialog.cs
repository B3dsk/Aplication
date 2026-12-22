namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    Button TotalDeleteAction()
    {
        RequireAdmin();
        var button=ActionButton("Total Delete – vybrať meradlá",ChooseTotalDelete);
        button.Name="TotalDeleteButton";button.ForeColor=Color.DarkRed;
        button.Padding=new Padding(Math.Max(34,button.Font.Height+20),8,14,8);
        button.Paint+=(_,e)=>DrawNavigationIcon(e.Graphics,button,"trash");
        return button;
    }
    async Task ChooseTotalDelete()
    {
        RequireAdmin();
        CheckDataIdle();
        var path=Database;
        if(!File.Exists(path))throw new InvalidOperationException("Najprv otvorte evidenciu.");
        var items=LocalRecords.DeleteCandidates(path);
        using var form=new Form{Text="Total Delete – výber meradiel",StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(780,530),MinimumSize=new Size(580,450),AutoScaleMode=AutoScaleMode.Dpi};
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(14)};
        form.Controls.Add(layout);
        for(int i=0;i<5;i++)layout.RowStyles.Add(i==1?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
        var searchBox=new TextBox{Dock=DockStyle.Fill,PlaceholderText="Hľadať podľa ID, názvu, sériového čísla alebo oddelenia"};
        var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true,IntegralHeight=false};
        var warning=new Label{AutoSize=true,Dock=DockStyle.Fill,Text="Vymažú sa aj kalibrácie, certifikáty, prílohy a história príjmov vybraných meradiel. ID sa už nebude dať použiť. Audit, zálohy, spoločné súbory a iné počítače zostanú bez zmeny."};
        var password=new TextBox{Dock=DockStyle.Fill,UseSystemPasswordChar=true,PlaceholderText="Heslo administrátora"};
        var bar=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill};
        var next=new Button{AutoSize=true,ForeColor=Color.DarkRed};
        var cancel=new Button{Text="Zrušiť",AutoSize=true,DialogResult=DialogResult.Cancel};
        form.CancelButton=cancel;
        bar.Controls.AddRange([next,cancel]);
        layout.Controls.Add(searchBox);layout.Controls.Add(list);layout.Controls.Add(warning);
        layout.Controls.Add(password);layout.Controls.Add(bar);
        var selected=new HashSet<LocalRecords.DeleteTarget>();
        void CountSelected(){
            next.Text=$"DELETE – skontrolovať výber ({selected.Count})";
            next.Enabled=selected.Count>0&&password.TextLength>0;
        }
        void Filter(){
            list.BeginUpdate();
            list.Items.Clear();
            foreach(var item in items)
                if(item.ToString().Contains(searchBox.Text.Trim(),StringComparison.CurrentCultureIgnoreCase))
                    list.Items.Add(item,selected.Contains(item));
            list.EndUpdate();
        }
        list.ItemCheck+=(_,e)=>{
            var item=(LocalRecords.DeleteTarget)list.Items[e.Index];
            if(e.NewValue==CheckState.Checked)selected.Add(item);else selected.Remove(item);
            CountSelected();
        };
        searchBox.TextChanged+=(_,_)=>Filter();
        password.TextChanged+=(_,_)=>CountSelected();
        Filter();CountSelected();
        next.Click+=(_,_)=>{
            using var confirm=new Form{Text=$"Trvalo vymazať meradlá ({selected.Count})?",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(600,380)};
            var summary=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true};
            summary.Items.AddRange(selected.OrderBy(i=>i.Asset).Cast<object>().ToArray());
            var stop=new Button{Dock=DockStyle.Bottom,Height=40,Text="Zrušiť",DialogResult=DialogResult.Cancel};
            var remove=new Button{Dock=DockStyle.Bottom,Height=40,ForeColor=Color.DarkRed,Text="DELETE – trvalo vymazať uvedené meradlá",DialogResult=DialogResult.Yes};
            confirm.Controls.AddRange([summary,remove,stop]);
            confirm.CancelButton=stop;confirm.AcceptButton=stop;
            if(confirm.ShowDialog(form)==DialogResult.Yes)form.DialogResult=DialogResult.OK;
        };
        if(form.ShowDialog(this)!=DialogResult.OK)return;
        CheckDataIdle();
        if(Database!=path)throw new InvalidOperationException("Databáza sa zmenila.");
        var targets=selected.ToArray();
        var secret=password.Text;
        password.Clear();
        var mirror=Mirror;
        await Run(()=>{
            PublishSharedSnapshot(path,RequireSyncFolder()).GetAwaiter().GetResult();
            LocalRecords.TotalDelete(path,Accounts,secret,targets,central,sharedUsers);
            var message=$"Vymazané meradlá: {targets.Length}.";
            try{LocalRecords.Sync(path,mirror);return message+" Excel aktualizovaný.";}
            catch{return message+" Excel čaká na synchronizáciu.";}
        });
        RefreshSidebarCounts();
    }
}
