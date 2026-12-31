using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Markup;
using Microsoft.Win32;

namespace AnimeRenamer
{
    public partial class App
    {
        [STAThread]
        public static void Main()
        {
            var application = new Application();
            try { application.Run(new App().Window); }
            catch (Exception e) { MessageBox.Show(e.GetBaseException().Message, "番序"); }
        }

        public readonly Window Window;
        Library library;
        Title title;
        List<Episode> episodes;
        int page;
        bool busy, editingTracks;
        string history = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AnimeRenamer","History");

        T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBox Box(string name) { return Get<TextBox>(name); }
        ListBox List(string name) { return Get<ListBox>(name); }
        DataGrid Table(string name) { return Get<DataGrid>(name); }
        void Show(string name,bool visible) { Get<UIElement>(name).Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }
        void Say(string name,string value)
        {
            var block = Get<TextBlock>(name);
            block.Text=value;
            block.ToolTip=value;
        }
        void Status(string value) { Say("Status",value); }
        static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        void Error(string s) { MessageBox.Show(Window,s,"请核对",MessageBoxButton.OK,MessageBoxImage.Warning); }
        bool Confirm(string s) { return MessageBox.Show(Window,s,"番序 · 请确认",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes; }

        public App(string namingPath=null)
        {
            this.namingPath=namingPath??Naming.ConfigPath;
            parts=Naming.Load(this.namingPath);
            var asm=Assembly.GetExecutingAssembly();
            using (var input=asm.GetManifestResourceStream("Main.xaml")) Window=(Window)XamlReader.Load(input);
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width);
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height);
            Window.Closing+=(s,e)=> { if(busy) { e.Cancel=true; Status("正在处理，请稍候再关闭。"); } };
            Window.PreviewDragOver+=(s,e)=> {
                e.Effects=page==0 && !busy && !TokenOpen && !NamingOpen && !DiscoveryOpen && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled=true;
            };
            Window.PreviewDrop+=(s,e)=> {
                e.Handled=true;
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if (page!=0 || busy || TokenOpen || NamingOpen || DiscoveryOpen) return;
                if(paths!=null) ImportFolders(paths);
            };
            Btn("TokenBadge").Click+=(s,e)=>TokenSettings(true);
            Btn("CloseToken").Click+=(s,e)=>TokenSettings(false);
            Btn("TestToken").Click+=(s,e)=>CheckToken(false);
            Btn("SaveToken").Click+=(s,e)=>CheckToken(true);
            Btn("RemoveToken").Click+=(s,e)=>RemoveToken();
            Window.PreviewKeyDown+=(s,e)=>{
                if(!TokenOpen || e.Key!=Key.Escape) return;
                e.Handled=true;
                if(!busy) TokenSettings(false);
            };
            TokenInput.PasswordChanged+=(s,e)=>{
                TokenMessage("");
                UpdateTokenActions();
            };
            RefreshToken();
            Box("Folder").TextChanged+=(s,e)=>Show("Placeholder",Box("Folder").Text.Length==0);
            InitQueue();
            InitDiscovery();
            InitNaming();
            Btn("Search").Click+=(s,e)=>Search();
            Box("Query").KeyDown+=(s,e)=>{ if(e.Key==Key.Enter) Search(); };
            List("Results").SelectionChanged+=(s,e)=>SelectTitle();
            Btn("VideoTab").Click+=(s,e)=>Switch(false);
            Btn("TrackTab").Click+=(s,e)=>Switch(true);
            Table("Videos").SelectionChanged+=(s,e)=>Details();
            Table("Tracks").SelectionChanged+=(s,e)=>Details();
            List("Episodes").MouseDoubleClick+=(s,e)=>Assign(false);
            Btn("Sequence").Click+=(s,e)=>Assign(true);
            Btn("Batch").Click+=(s,e)=>BatchGroup();
            Btn("Next").Click+=(s,e)=>Next();
            Btn("Back").Click+=(s,e)=>Page(page==3?0:page-1);
            Btn("Export").Click+=(s,e)=>Export();
            Btn("Undo").Click+=(s,e)=>Undo();
            Table("Changes").SelectionChanged+=(s,e)=>{
                var c=Table("Changes").SelectedItem as Change;
                Box("Paths").Text=c==null ? "" : c.Detail;
            };
            Box("Filter").TextChanged+=(s,e)=>Filter();
            var grid=Table("Changes");
            Column(grid,"动作","Action",64);
            Column(grid,"类型","Kind",96);
            Column(grid,"原始路径","SourceLabel",0);
            Column(grid,"目标路径","TargetLabel",0);
            Column(grid,"依据 / 状态","Reason",180);
            Page(0);
        }

        PasswordBox TokenInput { get { return Get<PasswordBox>("TokenInput"); } }
        bool TokenOpen { get { return Get<Grid>("TokenPanel").Visibility==Visibility.Visible; } }
        bool configured;

        void RefreshToken()
        {
            var store=TokenStore.Current;
            string source;
            try {
                configured=store.Read().Length>0;
                source=store.HasOverride ? "当前使用番序保存的令牌，优先于环境变量。" :
                    configured ? "当前使用 Windows 环境变量中的令牌。" : "尚未配置令牌。";
            } catch(Exception) {
                configured=false;
                source="无法读取当前配置，请重新保存或移除已保存令牌。";
            }
            var button=Btn("TokenBadge");
            button.Background=Color(configured?"#E5F6F2":"#FFF0E0");
            button.Foreground=Color(configured?"#006B63":"#934611");
            button.BorderBrush=button.Background;
            Say("TokenText",configured?"TMDB 令牌 · 已配置":"TMDB 令牌 · 未配置");
            Say("TokenSource",source);
            Show("RemoveToken",store.HasOverride);
            UpdateTokenActions();
        }
        void UpdateTokenActions()
        {
            bool entered;
            using(var secret=TokenInput.SecurePassword) entered=secret.Length>0;
            Show("TokenPlaceholder",!entered);
            Btn("SaveToken").IsEnabled=entered;
            Btn("TestToken").IsEnabled=entered || configured;
        }
        void TokenMessage(string value, bool error=false)
        {
            Get<TextBlock>("TokenMessage").Foreground=Color(error?"#A14435":"#006B63");
            Say("TokenMessage",value);
        }
        void TokenSettings(bool open)
        {
            if(busy) return;
            TokenInput.Clear();
            TokenMessage("");
            RefreshToken();
            Get<DockPanel>("MainPanel").IsEnabled=!open;
            Show("TokenPanel",open);
            if(open) TokenInput.Focus();
            else Btn("TokenBadge").Focus();
        }
        async void CheckToken(bool save)
        {
            if(busy) return;
            var store=TokenStore.Current;
            string input=TokenInput.Password;
            busy=true;
            Get<Grid>("TokenPanel").IsEnabled=false;
            TokenMessage("正在连接 TMDB 验证令牌…");
            try {
                await Task.Run(()=>{
                    if(save) store.ValidateAndSave(input,Tmdb.Validate);
                    else Tmdb.Validate(input.Length==0 ? store.Read() : input);
                });
                if(save) TokenInput.Clear();
                RefreshToken();
                TokenMessage(save ? "验证通过，令牌已加密保存并立即生效。" :
                    input.Length==0 ? "当前令牌验证通过。" : "输入的令牌验证通过，尚未保存。");
            } catch(IOException ex) {
                TokenMessage(ex.Message,true);
            } catch(Exception) {
                TokenMessage("无法验证或保存令牌，请检查网络和当前账户的本地存储权限。",true);
            } finally {
                input=null;
                busy=false;
                Get<Grid>("TokenPanel").IsEnabled=true;
            }
        }
        void RemoveToken()
        {
            if(!Confirm("移除番序保存的令牌？如有环境变量配置，将恢复使用它。")) return;
            try {
                TokenStore.Current.Remove();
                TokenInput.Clear();
                RefreshToken();
                TokenMessage(configured?"已移除，已恢复使用环境变量。":"已移除保存的令牌。");
            } catch(Exception) { TokenMessage("移除失败，请检查本地存储权限。",true); }
        }

        async void Work(string text, Func<Task> action)
        {
            if(busy) return;
            busy=true;
            Btn("TokenBadge").IsEnabled=false;
            Get<UIElement>("Workspace").IsEnabled=Get<UIElement>("Actions").IsEnabled=false;
            Show("Busy",true);
            Status(text);
            try { await action(); }
            catch(Exception e) { Status(e.Message); Error(e.Message); }
            finally {
                busy=false;
                Btn("TokenBadge").IsEnabled=true;
                Get<UIElement>("Workspace").IsEnabled=Get<UIElement>("Actions").IsEnabled=true;
                Show("Busy",false);
            }
        }
        void Page(int step)
        {
            page=step;
            var labels=new[]{"批量导入","匹配条目","核对映射","预览执行"};
            var steps=Get<StackPanel>("Steps").Children;
            steps.Clear();
            for(int i=0;i<4;i++) {
                if(i!=0) steps.Add(new Border {Width=26, Height=1, Background=Color("#CCD9DF"), Margin=new Thickness(12,0,12,0)});
                bool active=i<=step;
                steps.Add(new Border {Background=Color(active?"#007F76":"#EAF0F5"), CornerRadius=new CornerRadius(14), Width=26, Height=26,
                    Child=new TextBlock {Text=i<step?"✓":(i+1).ToString(),Foreground=Color(active?"White":"#5F7184"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
                steps.Add(new TextBlock {Text=labels[i],Margin=new Thickness(7,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                    FontWeight=FontWeights.DemiBold,Foreground=Color(active?"#006F66":"#627688")});
            }
            Show("Import",step==0 && jobs.Count==0); Show("Queue",step==0 && jobs.Count>0);
            Show("NamingButton",step==0 || step==3);
            Show("QueueParent",step==0 && jobs.Count>0);
            Show("Metadata",step==1); Show("Mapping",step==2); Show("Preview",step==3);
            Show("Back",step>=2); Show("ToQueue",step==1 || step==2);
            Show("Next",step!=0 || jobs.Count>0); Show("Export",step==3); Show("Undo",false); Show("RetryAll",false);
            Btn("Back").Content=step==3?"返回队列":"上一步";
            Btn("Next").Content=new[]{"预览就绪计划  →","核对文件  →","保存到队列","确认批量执行"}[step];
            Btn("Next").IsEnabled=step!=1 || title!=null;
            Say("Heading",new[]{"导入动画目录","匹配 TMDB 条目","核对文件与剧集","预览批量整理计划"}[step]);
            if(step==0) {
                if(jobs.Count>0) { RefreshQueue(); return; }
                Say("Intro","支持多选或拖放。导入后会将提取的片名发送给 TMDB，确认计划后才会改名。");
                Status("支持视频、外置字幕与 MKA 音轨    ·    保留文件内容    ·    不覆盖已有文件");
            } else if(step==1) {
                Say("Intro",library.Root);
                Status(Counts() + "    ·    请核对原名、简介及日期，再选中所需的季。");
            } else if(step==2) {
                Say("Intro",title.Label+"    ·    "+title.Original+"    ·    "+library.Root);
                Switch(editingTracks);
            } else {
                PreviewBatch();
            }
        }
        string Counts()
        {
            return string.Join("    ",new[]{"视频","字幕","外置音轨","其他"}.Select(k=>k+" "+library.Entries.Count(x=>x.Kind==k)));
        }

        void ClearTitle()
        {
            title=null;
            Btn("Next").IsEnabled=false;
            Say("Title","请选择匹配的 TMDB 条目"); Say("Original",""); Say("Overview",""); Box("Link").Text="";
            Say("SeasonHint",""); Show("Replacement",false); Show("Seasons",false);
            List("Seasons").ItemsSource=null;
        }
        void Search()
        {
            string query=Box("Query").Text;
            Work("正在搜索 TMDB…",async ()=>{
                ClearTitle();
                List("Results").ItemsSource=null;
                var results=await Task.Run(()=>Tmdb.Search(query));
                List("Results").ItemsSource=results;
                Status(results.Length==0?"此次搜索没有匹配结果，请尝试原名或 TMDB 编号。":Counts()+"    ·    请选择条目查看详情。");
            });
        }
        void SelectTitle()
        {
            var choice=List("Results").SelectedItem as Title;
            if(choice==null) return;
            Work("正在获取简体中文条目详情…",async ()=>{
                ClearTitle();
                try { title=await Task.Run(()=>Tmdb.Detail(choice)); }
                catch { List("Results").SelectedIndex=-1; throw; }
                DisplayTitle();
            });
        }
        void Next()
        {
            if(page==0) { Page(3); return; }
            if(page==1) {
                var seasons=List("Seasons").SelectedItems.Cast<Season>().OrderBy(x=>x.season_number).ToArray();
                Work("正在加载并检查完整剧集列表…",async ()=>{
                    var data=await Task.Run(()=>Tmdb.Episodes(title,seasons));
                    bool reset=episodes==null || lastTitle!=title.Link || !data.Select(x=>x.Code).SequenceEqual(episodes.Select(x=>x.Code));
                    episodes=data; lastTitle=title.Link;
                    if(reset) {
                        var normal=seasons.Where(x=>x.season_number>0).ToArray();
                        foreach(var v in library.Videos) {
                            v.Number="";
                            v.SuggestedCode=v.SubtitleHint=null;
                            v.HintSources=null;
                            v.SubtitleCue=null;
                            v.ExactSubtitle=false;
                            if(!title.Tv || v.File.Special || Specials.IsOva(v) || !v.Episode.HasValue) continue;
                            int s=v.Season ?? (normal.Length==1 ? normal[0].season_number : -1);
                            var ep=data.FirstOrDefault(e=>e.season_number==s && e.episode_number==v.Episode);
                            if(ep!=null) v.Number=ep.Code;
                        }
                        if(title.Tv) await Task.Run(()=>Specials.Suggest(library,data));
                    }
                    SetupTables();
                    Page(2);
                });
            } else if(page==2) {
                Commit();
                string main=Box("ReplaceTitle").Text;
                var pending=library.Tracks.FirstOrDefault(t=>t.VideoName==Library.Decide);
                if(pending!=null) {
                    Switch(true);
                    Table("Tracks").SelectedItem=pending;
                    Table("Tracks").ScrollIntoView(pending);
                    Status("请双击对应视频列，选择实际视频或明确标为未匹配。");
                    return;
                }
                if(title.Tv && library.Videos.Any(v=>Specials.SourcesChanged(library,v))) {
                    Work("正在重新核对 OVA 字幕…",async ()=>{
                        var previous=library.Videos.Where(Specials.IsOva).Where(v=>v.Number!=v.SuggestedCode)
                            .ToDictionary(v=>v,v=>v.Number);
                        await Task.Run(()=>Specials.Suggest(library,episodes));
                        foreach(var item in previous) item.Key.Number=item.Value;
                        SetupTables();
                        Switch(false);
                        Status("字幕对应关系已变化，已更新 OVA 建议。请核对后再次保存。");
                    });
                    return;
                }
                var suggestions=library.Videos.Where(v=>!v.Keep && !v.ExactSubtitle && v.SuggestedCode!=null &&
                    Plan.Names.Equals(v.SuggestedCode,v.Number)).ToList();
                if(suggestions.Count>0 && !Confirm("以下 OVA 只有近似字幕依据，已逐项核对并采用这些建议？\n"+
                    string.Join("\n",suggestions.Take(5).Select(v=>v.Source+"\n"+v.SubtitleCue+" → "+v.SubtitleHint))+
                    (suggestions.Count>5?"\n共 "+suggestions.Count+" 项，完整建议见识别依据。":""))) return;
                int uncertain=library.Videos.Count(v=>!v.Keep && (v.Uncertain || (v.ReleaseGroup!="" && v.ReleaseGroup!=v.Group)));
                if(uncertain>0 && !Confirm(uncertain+" 个视频有未识别标记、组名冲突或组名变更。\n已逐项核对组名与版本，并确认空白组名表示无组名？")) return;
                Work("正在检查目标路径及冲突…",async ()=>{
                    var value=await Task.Run(()=>Plan.Build(library,title,episodes,main,parts));
                    editing.ConfirmedMain=main;
                    editing.Plan=value; editing.Data=library; editing.Match=title; editing.Episodes=episodes;
                    editing.Query=Box("Query").Text;
                    editing.Hits=(List("Results").ItemsSource as Title[])??new[]{title};
                    editing.Issue=null; editing.Failed=false; editing.Manual=true; editing.Run=null;
                    Page(0);
                });
            } else if(page==3) ExecuteBatch();
        }
        string lastTitle;
        void Filter()
        {
            if(previewRows==null) return;
            var q=Box("Filter").Text.Trim();
            Show("FilterHint",q.Length==0);
            Table("Changes").ItemsSource=previewRows.Where(c=>(c.Kind+c.Action+c.Detail).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            Table("Changes").SelectedIndex=0;
        }
        static DataGridLength Width(int n) { return n==0 ? new DataGridLength(1,DataGridLengthUnitType.Star) : new DataGridLength(n); }
        static void Column(DataGrid g,string header,string key,int width,bool edit=false)
        {
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,new Binding(key)));
            style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center));
            g.Columns.Add(new DataGridTextColumn {Header=header,Binding=new Binding(key){Mode=edit?BindingMode.TwoWay:BindingMode.OneWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},
                IsReadOnly=!edit,Width=Width(width),MinWidth=width==0?195:48,ElementStyle=style});
        }
        void SetupTables()
        {
            var grid=Table("Videos");
            grid.ItemsSource=null; grid.Columns.Clear();
            grid.Columns.Add(new DataGridCheckBoxColumn {Header="保留",Binding=new Binding("Keep"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=52});
            Column(grid,"原始视频","Source",0);
            if(title.Tv) Column(grid,"TMDB 集号","Number",100,true);
            if(parts.HasFlag(NameParts.Group)) Column(grid,"压制组","Group",119,true);
            foreach(var field in Naming.Selected(parts).Where(f=>f.Part!=NameParts.Group))
                Column(grid,field.Label,"Tags["+field.Key+"]",104,true);
            Column(grid,"版本","Version",98,true);
            Column(grid,"识别依据","ReviewNotes",155);
            grid.ItemsSource=library.Videos;
            grid.SelectedItem=library.Videos.FirstOrDefault(v=>!v.Keep && v.SubtitleHint!=null)??library.Videos.FirstOrDefault();
            if(grid.SelectedItem!=null) grid.ScrollIntoView(grid.SelectedItem);
            grid=Table("Tracks");
            grid.ItemsSource=null; grid.Columns.Clear();
            Column(grid,"类型","Kind",83);
            Column(grid,"原始附件","Source",0);
            grid.Columns.Add(new DataGridComboBoxColumn { Header="对应视频（双击选择）", Width=Width(0), MinWidth=195,
                ItemsSource=new[]{Library.Decide,Library.Unmatched}.Concat(library.Videos.Select(v=>v.Source)).ToArray(),
                SelectedItemBinding=new Binding("VideoName"){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged}});
            Column(grid,"语言 / 类型 / 版本","Suffix",156,true);
            Column(grid,"匹配依据","Notes",165);
            grid.ItemsSource=library.Tracks;
            grid.SelectedIndex=0;
            List("Episodes").ItemsSource=episodes;
            Show("EpisodePane",title.Tv);
        }
        void Commit()
        {
            foreach(var name in new[]{"Videos","Tracks"}) {
                var g=Table(name);
                g.CommitEdit(DataGridEditingUnit.Cell,true);
                g.CommitEdit(DataGridEditingUnit.Row,true);
            }
        }
        void Switch(bool tracks)
        {
            Commit();
            editingTracks=tracks;
            Show("Tracks",tracks); Show("VideoPane",!tracks);
            Show("Batch",!tracks && parts.HasFlag(NameParts.Group));
            Btn("VideoTab").Content="视频  "+library.Videos.Count;
            Btn("TrackTab").Content="字幕与音轨  "+library.Tracks.Count+" 组";
            Btn("VideoTab").IsEnabled=tracks; Btn("TrackTab").IsEnabled=!tracks;
            Say("Instructions",tracks?"双击编辑对应视频和后缀，不含首个句点。未匹配项将留在原位。":
                "双击编辑。"+(title.Tv?"集号仅供核对，如 S01E01。":"")+"勾选保留可跳过视频及附件，SP 默认保留。");
            Status("附件待确认 "+library.Tracks.Count(x=>x.VideoName==Library.Decide)+" 组    ·    请核对组名、语言及版本区别。");
            Details();
        }
        void Details()
        {
            if(library==null) return;
            var video=Table("Videos").SelectedItem as Video;
            var track=Table("Tracks").SelectedItem as Track;
            string text="";
            if(editingTracks && track!=null) text=track.Source+"  →  "+track.VideoName+"\n"+track.Notes;
            if(!editingTracks && video!=null) {
                var ep=episodes==null?null:episodes.FirstOrDefault(x=>x.Code==video.Number);
                text=video.Source+"   "+(ep==null?"":ep.Label)+"\n"+video.ReviewNotes+"    附件 "+library.Tracks.Count(x=>x.VideoName==video.Source)+" 组";
            }
            Say("Details",text);
        }
        void BatchGroup()
        {
            Commit();
            var grid=Table("Videos");
            var selection=grid.SelectedItems.Cast<Video>().ToArray();
            if(selection.Length==0) { Error("请先选择视频，可用 Ctrl 或 Shift 多选。"); return; }
            var panel=new StackPanel { Margin=new Thickness(22) };
            var dialog=new Window {Title="设置压制组",Owner=Window,Width=435,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
                FontFamily=Window.FontFamily,FontSize=14,Content=panel};
            panel.Children.Add(new TextBlock {Text="对选中的 "+selection.Length+" 个视频使用以下组名，留空表示无组名。"});
            var field=new TextBox {Text=selection[0].Group,Margin=new Thickness(0,14,0,16),Padding=new Thickness(8)};
            panel.Children.Add(field);
            var apply=new Button {Content="应用到所选视频",Style=(Style)Window.Resources["Primary"],IsDefault=true,HorizontalAlignment=HorizontalAlignment.Right};
            apply.Click+=(s,e)=>dialog.DialogResult=true;
            panel.Children.Add(apply);
            if(dialog.ShowDialog()!=true) return;
            foreach(var v in selection) v.Group=field.Text;
            grid.Items.Refresh();
        }
        void Assign(bool sequence)
        {
            Commit();
            var first=List("Episodes").SelectedItem as Episode;
            var grid=Table("Videos");
            var videos=grid.SelectedItems.Cast<Video>().OrderBy(x=>grid.Items.IndexOf(x)).ToList();
            if(first==null || videos.Count==0 || (!sequence && videos.Count>1)) { Error("请先选择视频与起始剧集。多选视频请使用依次分配。"); return; }
            var range=episodes.SkipWhile(x=>x!=first).TakeWhile(x=>x.season_number==first.season_number).Take(videos.Count).ToList();
            if(range.Count!=videos.Count) { Error("所选视频超出本季剩余集数，请分季分配。"); return; }
            if(sequence && !Confirm("按表格当前顺序分配并取消这些视频的保留标记？\n"+videos.First().Source+" → "+range.First().Code+"\n"+
                videos.Last().Source+" → "+range.Last().Code+"\n共 "+videos.Count+" 集，请逐集复核。")) return;
            for(int i=0;i<videos.Count;i++) { videos[i].Number=range[i].Code; videos[i].Keep=false; }
            grid.Items.Refresh(); Details();
        }
    }
}
