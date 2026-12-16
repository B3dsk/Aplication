namespace CckMc.Desktop;

internal static class AccountMigration
{
    internal sealed record Review(string Name,string Role,string Department,bool Active,string Source,bool Conflict);
    internal static Review[] Compare(IEnumerable<(string Source,AppUser[] Users)> databases)
    {
        var entries=databases.SelectMany(db=>db.Users.Select(u=>new Review(u.Name,u.Role,u.Department,u.Active,db.Source,false))).ToArray();
        static string Key(string value)=>value.Trim().Normalize().ToUpperInvariant();
        var names=entries.GroupBy(x=>Key(x.Name)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var departments=entries.Where(x=>x.Role=="department"&&x.Active).GroupBy(x=>Key(x.Department))
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        return entries.Select(e=>e with{Conflict=names.Contains(Key(e.Name))||
            (e.Active&&e.Role=="department"&&departments.Contains(Key(e.Department)))||e.Role=="admin"})
            .OrderByDescending(e=>e.Conflict).ThenBy(e=>e.Name).ToArray();
    }
    internal static void Verify(){
        var rows=Compare([("A",[new("Demo","department","QA",true),new("local","admin","",true)]),
                          ("B",[new("demo","quality","",false),new("Other","department","qa",true)])]);
        if(rows.Length!=4||rows.Any(r=>!r.Conflict))throw new Exception("Account migration conflict check");
    }
}
