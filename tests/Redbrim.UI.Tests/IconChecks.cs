using Redbrim.App;

internal static partial class Program
{
    private static async Task VerifyApplicationIcons(LauncherWindow window,Options options)
    {
        options.Apps=true;
        options.WindowsSearch=true;
        options.Everything=false;
        string[] names=["微信","微信开发者工具","企业微信"];
        IEnumerable<Row> Results()=>window.Rows.Items.Cast<Row>();
        Row? App(string name)=>Results().FirstOrDefault(r=>r.Item.Kind==Kind.App &&
            r.Item.Path!=null && r.Title.StartsWith(name,StringComparison.Ordinal) &&
            (name!="微信" || r.Title==name));

        window.Query.Text="微信";
        await WaitForAsync(()=>names.All(name=>App(name)!=null));
        // Allow the Windows Search debounce and 1.5-second search budget to elapse.
        await Task.Delay(1650);
        await WaitForAsync(()=>names.All(name=>App(name)?.Icon!=null));
        Check(Results().Any(r=>r.Item.Kind is Kind.Document or Kind.Directory),"mixed application and file result batch");
        foreach (var name in names)
        {
            var row=App(name);
            Check(row!=null,"installed application "+name);
            Check(row?.Icon is { IsFrozen:true } && row.GlyphVisibility==System.Windows.Visibility.Collapsed,
                "application icon after mixed search "+name);
        }

        // Clip the list before the first private file without replacing the mixed result set.
        var height=window.Rows.Height;
        try
        {
            window.Rows.Height=Math.Min(height,Results().TakeWhile(r=>r.Item.Kind==Kind.App).Count()*52);
            Save(window,"wechat-icons");
        }
        finally { window.Rows.Height=height; }
    }
}
