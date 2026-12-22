using System.ComponentModel;
using System.Data;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    // DataGridView loses its selection and scrolling when its DataSource is replaced.
    // IDs, not row numbers, make the restored position stable after sorting and sync.
    sealed record RegisterViewport(string? SelectedAsset,string? SelectedColumn,int SelectedIndex,
        string? FirstAsset,int FirstIndex,int? VisibleOffset,int HorizontalOffset,string? SortColumn,SortOrder SortDirection);

    static string? RegisterAsset(DataGridView view,int index)
    {
        if(index<0||index>=view.Rows.Count||view.Columns["ID"]==null||view.Rows[index].IsNewRow)return null;
        return Convert.ToString(view.Rows[index].Cells["ID"].Value);
    }

    static RegisterViewport? CaptureRegisterViewport(DataGridView view)
    {
        if(view.Rows.Count==0||view.Columns["ID"]==null)return null;
        int selected=view.CurrentCell?.RowIndex??-1;
        int first=view.FirstDisplayedScrollingRowIndex;
        int? offset=selected>=0&&first>=0&&view.Rows[selected].Displayed?selected-first:null;
        return new(RegisterAsset(view,selected),view.CurrentCell?.OwningColumn?.Name,selected,
            RegisterAsset(view,first),Math.Max(0,first),offset,view.HorizontalScrollingOffset,
            view.SortedColumn?.Name,view.SortOrder);
    }

    static void RestoreRegisterViewport(DataGridView view,RegisterViewport? saved)
    {
        if(saved==null||view.Rows.Count==0||view.Columns["ID"]==null)return;
        if(saved.SortColumn!=null&&view.Columns[saved.SortColumn] is DataGridViewColumn sort&&
            sort.SortMode!=DataGridViewColumnSortMode.NotSortable&&saved.SortDirection!=SortOrder.None)
        {
            // A new DataTable has no sort state.
            view.Sort(sort,saved.SortDirection==SortOrder.Descending?ListSortDirection.Descending:ListSortDirection.Ascending);
        }
        int Find(string? asset)
        {
            if(string.IsNullOrEmpty(asset))return -1;
            foreach(DataGridViewRow row in view.Rows)
                if(row.Visible&&!row.IsNewRow&&string.Equals(RegisterAsset(view,row.Index),asset,StringComparison.Ordinal))return row.Index;
            return -1;
        }
        int first=Find(saved.FirstAsset),selected=Find(saved.SelectedAsset);
        bool hasSelected=selected>=0;
        if(first<0)first=Math.Clamp(saved.FirstIndex,0,view.Rows.Count-1);
        if(!hasSelected)
            selected=Math.Clamp(saved.VisibleOffset.HasValue?first+saved.VisibleOffset.Value:saved.SelectedIndex,0,view.Rows.Count-1);
        var column=saved.SelectedColumn!=null?view.Columns[saved.SelectedColumn]:null;
        if(column==null||!column.Visible)column=view.Columns.Cast<DataGridViewColumn>().Where(c=>c.Visible).OrderBy(c=>c.DisplayIndex).FirstOrDefault();
        if(column!=null&&selected>=0&&view.Rows[selected].Visible)
        {
            view.ClearSelection();
            view.CurrentCell=view.Rows[selected].Cells[column.Index];
            view.Rows[selected].Selected=true;
        }
        // Keep the selected instrument at its previous screen offset. If sorting moved
        // it, follow its ID; if it disappeared, retain the closest surviving position.
        if(saved.VisibleOffset.HasValue&&hasSelected)first=Math.Clamp(selected-saved.VisibleOffset.Value,0,view.Rows.Count-1);
        if(view.Visible&&view.Rows[first].Visible&&!view.Rows[first].Frozen)
        {
            view.FirstDisplayedScrollingRowIndex=first;
            view.HorizontalScrollingOffset=Math.Max(0,saved.HorizontalOffset);
        }
    }

    static void VerifyRegisterViewport()
    {
        using var host=new Form{ClientSize=new Size(420,300),ShowInTaskbar=false,StartPosition=FormStartPosition.CenterScreen};
        using var view=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,
            AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None};
        host.Controls.Add(view);
        DataTable Data(string? excluded=null)
        {
            var data=new DataTable();data.Columns.Add("ID",typeof(string));data.Columns.Add("Meradlo",typeof(string));data.Columns.Add("Interval",typeof(int));
            for(int i=0;i<100;i++){var id=$"G-{i:000}";if(id!=excluded)data.Rows.Add(id,"Meradlo "+i,6);}
            return data;
        }
        void Bind(DataTable table)
        {
            view.DataSource=table;
            foreach(DataGridViewColumn col in view.Columns){col.Width=200;col.SortMode=DataGridViewColumnSortMode.Automatic;}
        }
        using var old=Data();Bind(old);host.Show();Application.DoEvents();
        view.Sort(view.Columns["ID"]!,ListSortDirection.Descending);
        view.CurrentCell=view.Rows[50].Cells["Meradlo"];view.FirstDisplayedScrollingRowIndex=46;view.HorizontalScrollingOffset=60;
        Application.DoEvents();
        var snapshot=CaptureRegisterViewport(view)??throw new InvalidOperationException("Register viewport was not captured.");
        if(snapshot.SelectedAsset==null||snapshot.FirstIndex<1||snapshot.VisibleOffset==null)
            throw new InvalidOperationException("Register viewport test did not scroll to the selected instrument.");
        using var updated=Data();
        updated.AsEnumerable().Single(row=>row.Field<string>("ID")==snapshot.SelectedAsset)["Interval"]=12;
        Bind(updated);RestoreRegisterViewport(view,snapshot);Application.DoEvents();
        if(RegisterAsset(view,view.CurrentCell?.RowIndex??-1)!=snapshot.SelectedAsset||
            view.CurrentCell?.OwningColumn?.Name!="Meradlo"||view.SortOrder!=SortOrder.Descending||view.SortedColumn?.Name!="ID"||
            RegisterAsset(view,view.FirstDisplayedScrollingRowIndex)!=snapshot.FirstAsset||
            view.HorizontalScrollingOffset!=snapshot.HorizontalOffset)
            throw new InvalidOperationException("Register edit lost selection, sorting or scrolling.");
        using var fewer=Data(snapshot.SelectedAsset);Bind(fewer);RestoreRegisterViewport(view,snapshot);
        if(view.FirstDisplayedScrollingRowIndex<=0||view.CurrentCell==null)
            throw new InvalidOperationException("Deleted selection returned register to top.");
        view.DataSource=null;host.Close();
    }
}
