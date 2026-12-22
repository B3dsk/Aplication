using System.Data;

namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    static void ArrangeRegister(DataGridView view)
    {
        if(view.Columns["Nasledujúca kalibrácia"] is not DataGridViewColumn next)return;
        next.DefaultCellStyle.Format="dd.MM.yyyy";
        next.DefaultCellStyle.NullValue=UiLanguage.T("Neurčená");
        int position=0;
        foreach(string name in new[]{"ID","Meradlo","Nasledujúca kalibrácia","Stav termínu","Metrologický stav","Stav","Oddelenie"})
        {
            if(view.Columns[name] is not DataGridViewColumn column)continue;
            column.DisplayIndex=position++;
            if(name is "ID" or "Meradlo")continue;
            column.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleCenter;
            column.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
        }
    }

    static void RegisterCell(object? sender,DataGridViewCellFormattingEventArgs e)
    {
        if(sender is not DataGridView view||e.RowIndex<0||e.ColumnIndex<0||e.CellStyle is not {} style)return;
        string column=view.Columns[e.ColumnIndex].Name;
        if(column is not ("Stav termínu" or "Metrologický stav" or "Stav" or "Výsledok" or "Upozornenie"))return;
        // The displayed value may already be translated.
        if(view.Rows[e.RowIndex].DataBoundItem is not DataRowView row||row[column] is not string value)return;
        var colors=StatusColors(value,DesktopThemes.Current);
        if(colors.text.IsEmpty)return;
        style.ForeColor=colors.text;
        style.BackColor=colors.fill;
        style.SelectionBackColor=colors.text;
        style.SelectionForeColor=colors.fill;
    }

    static (Color text,Color fill) StatusColors(string value,DesktopPalette palette)
    {
        bool dark=palette.Card.GetBrightness()<0.5f;
        return value switch
        {
            "prohibited" or "NEPOUŽÍVAŤ – červená zóna" or "failed" or "invalid" or "Po termíne" or "Nevyhovuje" => (palette.Danger,palette.AlertBackground),
            "restricted" or "Obmedzenie" or "Vyhovuje s obmedzením" or "Do 30 dní" or "Končí kalibrácia" =>
                dark ? (Color.FromArgb(255,215,132),Color.FromArgb(72,49,15)) : (Color.FromArgb(119,65,0),Color.FromArgb(255,239,201)),
            "Pripravené na výdaj" or "approved" or "Schválené na používanie" or "valid" or "Vyhovuje" or "Nad 60 dní" =>
                (palette.Good,dark?Color.FromArgb(19,55,43):Color.FromArgb(222,246,233)),
            "workshop" or "V dielni" => dark?(Color.FromArgb(153,204,255),Color.FromArgb(22,51,86)):(Color.FromArgb(15,76,151),Color.FromArgb(218,234,255)),
            "Interné spracovanie" or "31–60 dní" or "in_calibration" or "V kalibrácii / na kontrole" => (palette.Text,palette.Selection),
            "Stornované" or "Vydané" or "retired" or "Vyradené" or "Neurčený" or "Nevyhodnotené" or "unreviewed" => (palette.Muted,palette.Background),
            _ => (Color.Empty,Color.Empty)
        };
    }

    static void VerifyRegisterDesign()
    {
        using var sample=new DataTable();
        sample.Columns.Add("Stav");
        sample.Columns.Add("Nasledujúca kalibrácia",typeof(DateTime));
        int[] days=[-1,0,30,31,60,61];
        string[] expected=["Po termíne","Do 30 dní","Do 30 dní","31–60 dní","31–60 dní","Nad 60 dní","Neurčený","Vyradené"];
        foreach(int day in days)sample.Rows.Add("valid",DateTime.Today.AddDays(day));
        sample.Rows.Add("valid",DBNull.Value);
        sample.Rows.Add("retired",DateTime.Today.AddDays(-1));
        AddDueStatus(sample,"Stav");
        if(!sample.AsEnumerable().Select(row=>row.Field<string>("Stav termínu")).SequenceEqual(expected))
            throw new InvalidOperationException("Register due status regression.");
        foreach(var theme in DesktopThemes.All)
        foreach(string value in expected.Concat(new[]{"valid","failed","restricted","in_calibration","unreviewed","V dielni","Interné spracovanie","Pripravené na výdaj","Vydané","Stornované"}))
        {
            var (text,fill)=StatusColors(value,theme);
            if(text.IsEmpty||fill.IsEmpty||text==fill)throw new InvalidOperationException("Missing register colors.");
        }
    }
}
