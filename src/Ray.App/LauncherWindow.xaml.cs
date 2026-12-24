using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Ray.App.Sources;
using Ray.Core.Session;

namespace Ray.App;

internal partial class LauncherWindow : Window, IDisposable
{
    private readonly Options options;
    private Lazy<string?>? explorerDirectory;
    private readonly ProgramSource programs = new();
    private readonly FileSources files = new();
    private readonly Desktop desktop;
    private readonly CancellationTokenSource lifetime = new();
    private readonly QuerySessionGate gate = new();
    private Usage usage = new();
    private PreferencesWindow? preferences;
    private CancellationTokenSource? search;
    private Task ready = Task.CompletedTask;
    private bool editing, composing, suspended, disposing;
    private readonly DispatcherTimer everythingMonitor = new() { Interval=TimeSpan.FromSeconds(1) };
    private bool? everythingOnline;
    private int visibleCount = 6;
    private long sourceEpoch;
    private (bool,bool,bool,bool,bool) Sources => (options.Apps,options.Directory,options.Calculator,options.WindowsSearch,options.Everything);
    internal double SurfaceMargin => PanelBody.Margin.Left;

    public LauncherWindow(Options opts, bool integrateDesktop=true)
    {
        options=opts;
        monitorUpdates=integrateDesktop;
        plugins=new AppPlugins(opts,programs.ShortcutName,()=>explorerDirectory?.Value);
        InitializeComponent();
        desktop=new Desktop(this,integrateDesktop);
        Query.TextChanged+=(_,_)=> { if (!editing && !composing) Refresh(); };
        TextCompositionManager.AddPreviewTextInputStartHandler(Query,(_,_)=>BeginComposition());
        TextCompositionManager.AddPreviewTextInputUpdateHandler(Query,(_,_)=>BeginComposition());
        TextCompositionManager.AddPreviewTextInputHandler(Query,(_,_)=>EndComposition());
        everythingMonitor.Tick+=CheckEverything;
        PreviewKeyDown+=KeyDownHandler;
        PreviewKeyUp+=KeyUpHandler;
        Rows.PreviewMouseDown+=PointerDown;
        Rows.PreviewMouseUp+=PointerUp;
        if (integrateDesktop) Deactivated+=(_,_)=> { if (!suspended && !disposing) Dismiss(); };
        Closing+=(_,e)=> { if (!disposing && !Dispatcher.HasShutdownStarted && Application.Current?.MainWindow==this && IsActive)
            { e.Cancel=true; Dismiss(); } };
        SystemEvents.UserPreferenceChanged+=SystemChanged;
        DpiChanged+=(_,_)=> { if (IsVisible) _ = Dispatcher.BeginInvoke(()=>Desktop.Position(this)); };
        Appearance();
        SetBounds(640,6);
    }

    private void SystemChanged(object sender,UserPreferenceChangedEventArgs args) =>
        _ = Dispatcher.InvokeAsync(()=> { if (!disposing) { options.ApplyTheme(); Appearance(); } });

    private void Appearance()
    {
        if (SystemParameters.HighContrast || SystemParameters.IsRemoteSession)
        {
            PanelBody.Effect=null;
            PanelBody.Margin=new Thickness(0);
        }
    }
    internal void SetBounds(double width,int rows)
    {
        Width=width+2*SurfaceMargin;
        visibleCount=rows;
        Rows.MaxHeight=rows*52;
    }
    internal void Start(bool silent)
    {
        ready=programs.InitializeAsync(lifetime.Token);
        ScheduleUpdateChecks();
        var problem=desktop.SetHotkey(options.Hotkey);
        if (problem!=null)
        {
            options.Hotkey="";
            desktop.Notify(problem);
        }
        if (!silent) Wake();
        if (options.Hotkey=="Alt+Space" && !File.Exists(Path.Combine(LocalStore.Root,"settings","Options.json")) && problem==null)
        {
            desktop.Notify("Alt + Space 唤起搜索，将替代系统窗口菜单。点击礼帽可更换快捷键。");
            LocalStore.Save(options);
        }
    }
    private void CheckEverything(object? sender,EventArgs args)
    {
        if (everythingOnline==null || !IsVisible || composing || !options.Everything) return;
        bool current=FileSources.IsEverythingRunning();
        if (current==everythingOnline) return;
        sourceEpoch++;
        if (beforeActions!=null) Restore(beforeActions);
        else Refresh(Capture());
    }
    public void Toggle()
    {
        if (preferences?.Recording==true) return;
        if (IsVisible && IsActive) Dismiss();
        else Wake();
    }
    public void Wake()
    {
        if (disposing) return;
        if (preferences!=null) { preferences.Activate(); return; }
        if (!IsVisible)
        {
            if (!suspended && explorerDirectory==null && ExplorerDirectory.CaptureResolver() is {} resolve)
                explorerDirectory=new Lazy<string?>(resolve);
            usage=LocalStore.Load<Usage>();
            gate.StartNewSession();
            Desktop.Position(this);
            Show();
        }
        if (!Activate() && !IsActive) desktop.Notify("请点击搜索框，或从托盘重新唤起。");
        Query.Focus();
        Keyboard.Focus(Query);
    }
    private void Dismiss()
    {
        CancelPress();
        everythingMonitor.Stop();
        search?.Cancel();
        gate.StartNewSession();
        composing=false;
        helpShown=false;
        ResetNavigation();
        explorerDirectory=null;
        ResetPowerPrompt();
        pluginBatch=null;
        SetInput("");
        var undoLimit=Query.UndoLimit;
        Query.UndoLimit=0;
        Query.UndoLimit=undoLimit;
        ShowRows([]);
        Feedback.Visibility=Under.Visibility=Visibility.Collapsed;
        if (IsVisible) Hide();
    }
    private void ResetNavigation()
    {
        folder=null;
        target=null;
        beforeActions=null;
        history.Clear();
        limit=500;
    }
    private void SetInput(string value)
    {
        editing=true;
        Query.Text=value;
        Query.CaretIndex=Query.Text.Length;
        editing=false;
        InputState();
    }
    private void InputState()
    {
        bool layer=target!=null || folder!=null;
        Hat.Visibility=layer ? Visibility.Collapsed : Visibility.Visible;
        Context.Visibility=Up.Visibility=layer ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility=Query.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        Placeholder.Text=Query.Text.Length>0 || !layer ? "" : target==null ? "筛选当前目录" : "筛选动作";
        Mode.Text=target==null ? "当前目录" : "动作目标";
        Crumb.Text=target?.Name ?? folder ?? "";
        Crumb.ToolTip=target?.Path ?? Crumb.Text;
    }
    public void OpenPreferences()=>OpenSettings(false);
    public void CheckUpdates()
    {
        if (InstallingUpdate) return;
        OpenSettings(false);
        if (preferences is not { } page) return;
        page.Navigation.SelectedIndex=4;
        _ = page.CheckUpdatesAsync(checkOnly:true);
    }
    private void PluginPreferences()=>OpenSettings(true);
    private void OpenSettings(bool pluginPage,bool translate=false)
    {
        if (preferences!=null) { preferences.Activate(); return; }
        CancelPress();
        bool resume=IsVisible;
        suspended=true;
        search?.Cancel();
        if (resume) Hide();
        var sources=Sources;
        var saved=beforeActions??Capture();
        var currentService=options.TranslationService;
        preferences=new PreferencesWindow(new PreferencesModel
        {
            AvailableUpdate=KnownUpdate,
            CheckLatest=CheckLatestAsync,
            UpdateReady=()=>
            {
                RestartAfterUpdate=true;
                Application.Current.Shutdown();
            },
            Plugins=plugins, Options=options, SetHotkey=desktop.SetHotkey, SetStartup=Desktop.SetStartup, GetStartup=Desktop.GetStartup,
            Changed=()=>
            {
                ScheduleUpdateChecks();
                options.ApplyTheme();
                if (!LocalStore.Save(options)) desktop.Notify("设置仅在本次运行中生效，请检查目录权限。");
                if (Sources!=sources) { sourceEpoch++; sources=Sources; }
            },
            DescribeSources=()=>files.DescribeAsync(lifetime.Token),
            ClearHistory=()=>
            {
                if (!LocalStore.ClearHistory(out var empty)) return false;
                usage=empty;
                return true;
            }
        });
        preferences.Closed+=(_,_)=>
        {
            var trial=preferences?.TrialRequested==true;
            preferences=null;
            suspended=false;
            if (disposing || RestartAfterUpdate || !resume && !trial) return;
            _ = Dispatcher.InvokeAsync(()=>
            {
                if (disposing) return;
                if (trial)
                {
                    ResetNavigation();
                    SetInput("fy See you tomorrow.");
                    Wake();
                    Refresh();
                    return;
                }
                if (!options.Directory && folder!=null)
                {
                    ResetNavigation();
                    SetInput("");
                }
                else if (beforeActions!=null)
                {
                    SetInput(beforeActions.Text);
                    beforeActions=null;
                    target=null;
                }
                if (currentService!=options.TranslationService && plugins.Registry.Match(Query.Text,out _)?.Keyword=="fy")
                {
                    // Never resend the previous service's text to a different provider on closing settings.
                    SetInput("fy ");
                    saved=Capture() with { Selected=null };
                }
                Wake();
                Refresh(saved.Directory!=folder ? null : saved);
            });
        };
        if (translate) preferences.ShowTranslationSettings();
        else if (pluginPage) preferences.Navigation.SelectedIndex=3;
        preferences.Show();
        preferences.Activate();
    }

    private void FeedbackText(string? text, params (string Caption,Action Command)[] links)
    {
        Notice.Text=text ?? "";
        Links.Children.Clear();
        foreach (var link in links)
        {
            var button=new Button { Content=link.Caption,FontSize=13 };
            button.Click+=(_,_)=> { link.Command(); if (IsVisible) Query.Focus(); };
            Links.Children.Add(button);
        }
        Links.Visibility=links.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        Feedback.Visibility=string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        UpdatePanel();
    }
    private void UpdatePanel()
    {
        var expand=PowerPrompt.Visibility==Visibility.Visible || Rows.Visibility==Visibility.Visible || Feedback.Visibility==Visibility.Visible || Context.Visibility==Visibility.Visible;
        bool entering=expand && Under.Visibility!=Visibility.Visible && Under.ActualHeight==0;
        Under.Visibility=expand ? Visibility.Visible : Visibility.Collapsed;
        if (entering && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast && !SystemParameters.IsRemoteSession)
        {
            Under.Measure(new Size(Math.Max(1,Width-2*SurfaceMargin-2),double.PositiveInfinity));
            var height=Under.DesiredSize.Height;
            if (height>0) Under.BeginAnimation(MaxHeightProperty,new DoubleAnimation(0,height,TimeSpan.FromMilliseconds(115))
            {
                EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop
            });
        }
        else if (!expand) Under.BeginAnimation(MaxHeightProperty,null);
    }
    public void Dispose()
    {
        disposing=true;
        everythingMonitor.Stop();
        SystemEvents.UserPreferenceChanged-=SystemChanged;
        CompositionTarget.Rendering-=Presented;
        lifetime.Cancel();
        updateSchedule?.Cancel();
        search?.Cancel();
        search?.Dispose();
        programs.Dispose();
        files.Dispose();
        desktop.Dispose();
        lifetime.Dispose();
    }
}
