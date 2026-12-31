using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AnimeRenamer
{
    public partial class App
    {
        List<FolderChoice> choices;
        bool DiscoveryOpen { get { return choices!=null; } }

        void InitDiscovery()
        {
            Btn("BrowseParent").Click+=(s,e)=>Pick(true);
            Btn("QueueParent").Click+=(s,e)=>Pick(true);
            Btn("CloseDiscovery").Click+=(s,e)=>CloseDiscovery();
            Btn("CancelDiscovery").Click+=(s,e)=>CloseDiscovery();
            Window.PreviewKeyDown+=(s,e)=>{
                if(DiscoveryOpen && e.Key==Key.Escape) {
                    e.Handled=true;
                    CloseDiscovery();
                }
            };
            Get<CheckBox>("AllFolders").Click+=(s,e)=>{
                bool select=Get<CheckBox>("AllFolders").IsChecked==true;
                foreach(var choice in choices) choice.Include=select;
                List("Discovered").Items.Refresh();
                CountChoices();
            };
            List("Discovered").AddHandler(CheckBox.ClickEvent,new RoutedEventHandler((s,e)=>{
                if(e.OriginalSource is CheckBox) CountChoices();
            }));
            Btn("ImportSelection").Click+=(s,e)=>{
                var paths=choices.Where(c=>c.Include).Select(c=>c.Root).ToArray();
                if(paths.Length==0) return;
                CloseDiscovery();
                // A single checked item is already a work root. Do not rediscover its children.
                Work("正在加入所选目录…",()=>Enqueue(paths));
            };
        }

        async Task<Discovery> Discover(string root,bool parent)
        {
            stop=false;
            Show("StopBatch",true);
            Btn("StopBatch").Content="停止扫描";
            Btn("StopBatch").IsEnabled=true;
            Status("正在本地识别作品目录…");
            try {
                var result=await Task.Run(()=>Discovery.Find(root,parent,jobs,()=>stop,
                    n=>Window.Dispatcher.BeginInvoke(new Action(()=>Status("正在识别作品，已扫描 "+n+" 个目录…")))));
                if(stop) throw new OperationCanceledException();
                return result;
            } catch(OperationCanceledException) {
                Status("已停止扫描，没有新增任务。");
                return null;
            } finally {
                Btn("StopBatch").Content="完成当前项后停止";
                Show("StopBatch",false);
            }
        }

        void ShowDiscovery(string root,Discovery result)
        {
            choices=result.Choices;
            Say("ParentPath",root);
            List("Discovered").ItemsSource=choices;
            var notes=new List<string>(result.Notices);
            if(choices.Count==0) notes.Insert(0,"没有找到可新增的作品子目录。请检查目录层级或改用“选择文件夹”导入单部作品。");
            Box("DiscoveryNotes").Text=string.Join("\n",notes);
            Show("DiscoveryNotes",notes.Count>0);
            Get<DockPanel>("MainPanel").IsEnabled=false;
            Show("DiscoveryPanel",true);
            CountChoices();
            Get<CheckBox>("AllFolders").Focus();
            Status("选择要匹配的作品目录。");
        }

        void CountChoices()
        {
            int count=choices.Count(c=>c.Include);
            Get<CheckBox>("AllFolders").IsChecked=choices.Count>0 && count==choices.Count;
            Get<CheckBox>("AllFolders").IsEnabled=choices.Count!=0;
            Say("DiscoveryCount","已选 "+count+" / "+choices.Count+" 部");
            Btn("ImportSelection").IsEnabled=count>0;
        }
        void CloseDiscovery()
        {
            choices=null;
            List("Discovered").ItemsSource=null;
            Show("DiscoveryPanel",false);
            Get<DockPanel>("MainPanel").IsEnabled=true;
            Status("已返回，队列未改变。");
        }
    }
}
