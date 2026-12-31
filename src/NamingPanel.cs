using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AnimeRenamer
{
    public partial class App
    {
        readonly string namingPath;
        NameParts parts;
        bool NamingOpen { get { return Get<Grid>("NamingPanel").Visibility==Visibility.Visible; } }

        void InitNaming()
        {
            foreach(var field in Naming.Fields) {
                var example=new TextBlock {Text=field.Example, Foreground=Color("#61768A"),FontSize=13,
                    VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,0,0)};
                var line=new StackPanel {Orientation=Orientation.Horizontal};
                line.Children.Add(new TextBlock { Text=field.Label,FontWeight=FontWeights.DemiBold });
                line.Children.Add(example);
                var check=new CheckBox {Tag=field.Part,Content=line,Cursor=Cursors.Hand,
                    VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(8,0,0,0)};
                AutomationProperties.SetName(check,field.Label);
                check.Click+=(s,e)=>PreviewNaming();
                Get<UniformGrid>("NameChecks").Children.Add(new Border {Child=check,CornerRadius=new CornerRadius(6),
                    Padding=new Thickness(14,12,8,12),Margin=new Thickness(4),Background=Color("#F3F7FA")});
            }
            Btn("NamingButton").Click+=(s,e)=>NamingSettings(true);
            Btn("CancelNaming").Click+=(s,e)=>NamingSettings(false);
            Btn("CloseNaming").Click+=(s,e)=>NamingSettings(false);
            Btn("ResetNaming").Click+=(s,e)=>SetChecks(NameParts.Group);
            Btn("ApplyNaming").Click+=(s,e)=>ApplyNaming();
            Window.PreviewKeyDown+=(s,e)=>{
                if(NamingOpen && e.Key==Key.Escape) {
                    e.Handled=true;
                    NamingSettings(false);
                }
            };
            NamingBadge();
        }
        void NamingBadge()
        {
            Say("NamingCount",Naming.Selected(parts).Count()+" / "+Naming.Fields.Length);
            Btn("NamingButton").ToolTip=parts==NameParts.None?"不保留可选信息":"已选 "+string.Join("、",Naming.Selected(parts).Select(f=>f.Label));
        }
        CheckBox[] Checks()
        {
            return Get<UniformGrid>("NameChecks").Children.Cast<Border>().Select(b=>(CheckBox)b.Child).ToArray();
        }
        void SetChecks(NameParts value)
        {
            foreach(var box in Checks()) box.IsChecked=value.HasFlag((NameParts)box.Tag);
            PreviewNaming();
        }
        NameParts CheckedParts()
        {
            return Checks().Where(b=>b.IsChecked==true).Aggregate(NameParts.None,(value,b)=>value|(NameParts)b.Tag);
        }
        void PreviewNaming() { Say("NameSample",Naming.Example(CheckedParts())); }
        void NamingSettings(bool open)
        {
            if(busy) return;
            if(open) SetChecks(parts);
            Get<DockPanel>("MainPanel").IsEnabled=!open;
            Show("NamingPanel",open);
            if(open) Checks()[0].Focus();
            else Btn("NamingButton").Focus();
        }
        void ApplyNaming()
        {
            var next=CheckedParts();
            if(next==parts) { NamingSettings(false); return; }
            try { Naming.Save(namingPath,next); }
            catch(Exception e) { Error("命名选项未保存，请检查本地配置目录。\n"+e.Message); return; }
            parts=next;
            NamingBadge();
            NamingSettings(false);
            if(jobs.Count==0) return;
            Work("正在按新选项重建计划并检查冲突…",async ()=>{
                await Task.Run(()=>{
                    foreach(var job in jobs) job.Rebuild(parts);
                    BatchPlans.CheckConflicts(jobs);
                });
                if(page==3 && preview.SequenceEqual(jobs.Where(j=>j.Ready))) {
                    PreviewBatch();
                } else {
                    Page(0);
                    Status("已按新选项更新计划。就绪 "+jobs.Count(j=>j.Ready)+" 部，待处理 "+
                        jobs.Count(j=>j.Issue!=null || j.Conflict!=null)+" 部。");
                }
            });
        }
    }
}
