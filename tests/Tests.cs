using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AnimeRenamer;
using Application = System.Windows.Application;

class Tests
{
    static string work;
    static int count;
    static void Assert(bool ok,string name)
    {
        if (!ok) throw new Exception("FAIL: "+name);
        Console.WriteLine("PASS "+(++count)+"  "+name);
    }
    static void Block(Action a,string name)
    {
        try { a(); }
        catch(IOException) { Assert(true,name); return; }
        throw new Exception("Not blocked: "+name);
    }
    static void Add(string root,params string[] names)
    {
        foreach(var name in names) {
            var p=Path.Combine(root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllText(p,"sample "+name);
        }
    }
    static Title tv=new Title { media_type="tv",id=101,name="示例，下一站。",original_name="Sample",first_air_date="2021-10-01" };
    static List<Episode> eps=new List<Episode> {
        new Episode {season_number=0,episode_number=3,name="特典"},
        new Episode {season_number=1,episode_number=1,name="开始"},
        new Episode {season_number=2,episode_number=1,name="继续"},
        new Episode {season_number=2,episode_number=2,name="下集"}
    };
    static Plan Make(Library lib) { return Plan.Build(lib,tv,eps,tv.Main); }
    static void Series()
    {
        var root=Path.Combine(work,"[BDRip] Sample [7³ACG]");
        var one="Sample S01E01-[1080p][BDRIP][x265.OPUS]";
        Add(root,one+".mkv",one+".chs.ass",one+".cht.ass",one+".mka",one+".jpn.Commentary.MKA",
            "Subs\\"+one+".en.idx","Subs\\"+one+".en.sub","Sample S01E13.mp4","Sample S01E13.zh-Hans.forced.ass",
            "SPs\\NCOP.mkv","SPs\\NCOP.ass","SPs\\OAD.mkv","SPs\\OAD.mka","Fonts\\Font.ttf","orphan E67.srt","orphan E66.mka");
        var lib=Library.Scan(root);
        Assert(lib.Videos.All(x=>x.Group=="7³ACG"),"folder group");
        Assert(lib.Tracks.Single(x=>x.Files.Count==2).VideoName==one+".mkv","VobSub");
        Assert(lib.Tracks.Count(x=>x.VideoName==Library.Unmatched)==2,"unmatched subtitle & MKA");
        foreach(var v in lib.Videos) {
            if(v.Source.Contains("OAD")) { v.Number="S00E03";v.Keep=false; }
            else v.Number=v.Episode==13?"S02E01":"S01E01";
        }
        var plan=Make(lib);
        Assert(plan.Missing.Count==1 && plan.Missing[0].StartsWith("S02E02"),"missing episodes");
        Assert(plan.Rows.Count(x=>x.Create)==3,"3 season folders");
        Assert(plan.Rows.Any(x=>x.To.EndsWith(@"S2\示例，下一站。 (2021)S02E01.7³ACG.zh-Hans.forced.ass")),"multi-season remapping");
        Assert(plan.Rows.Any(x=>x.To.EndsWith(@"S1\示例，下一站。 (2021)S01E01.7³ACG.jpn.Commentary.MKA")),"language and commentary");
        Assert(plan.Rows.Any(x=>x.To.EndsWith(@"S0\示例，下一站。 (2021)S00E03.7³ACG.mka")),"special with MKA");
        var run=new Run(plan);
        run.Apply(work);
        Assert(File.Exists(Path.Combine(plan.Target,"SPs\\NCOP.ass")) && File.Exists(Path.Combine(plan.Target,"Fonts\\Font.ttf")),"SP and fonts retained");
        Assert(File.Exists(Path.Combine(run.Folder,"计划.json")) && run.Complete,"journal & verify");
        run.Undo();
        Assert(File.Exists(Path.Combine(root,one+".mkv")) && Directory.Exists(Path.Combine(root,"S1")),"undo without directory deletion");
        var again=Library.Scan(root);
        foreach(var v in again.Videos) v.Number=v.Episode==13?"S02E01":"S01E01";
        var second=Make(again);
        Assert(!second.Rows.Any(x=>x.Create),"season reuse");
        Block(()=>new Run(second).Apply(work,n=>{ if(n==3) throw new IOException("simulated"); }),"simulated interruption");
        second.Verify(false);
        Assert(true,"restored after failure");
        Add(root,"changed.txt");
        Block(()=>new Run(second).Apply(work),"stale plan");
        Directory.CreateDirectory(second.Target);
        Block(()=>second.Check(),"root conflict");
        Screen(lib,plan);
    }
    static void Movie()
    {
        var root=Path.Combine(work,"[SweetSub&VCB-Studio] Film");
        Add(root,"Film.mkv","Film.chs.ass","Film.mka","SP\\Trailer.mkv");
        var lib=Library.Scan(root);
        var movie=new Title {media_type="movie",id=14,title="电影：示例",release_date="2022-04-12"};
        var plan=Plan.Build(lib,movie,new List<Episode>(),movie.Main);
        Assert(plan.Rows.Count(x=>x.To.Contains("电影：示例 (2022).SweetSub&VCB-Studio."))==3 &&
            !plan.Rows.Any(x=>x.Create),"movie naming");
        new Run(plan).Apply(work);
        var renamed=Library.Scan(plan.Target);
        var same=Plan.Build(renamed,movie,new List<Episode>(),movie.Main);
        Assert(!same.Rows.Any(c=>c.Move),"idempotent movie");
    }
    static void Parsing()
    {
        var folder=Path.Combine(work,"[BDrip] Awajima Hyakkei S01 [7³ACG]");
        Add(folder,"Awajima S01E01-[1080p][BDRIP][x265.OPUS].mkv","Awajima S01E01.chs.ass",
            "Awajima S01E01.jpn.Commentary.mka","[LoliHouse] Awajima [02].mkv","[OtherGroup] Awajima [03].mkv",
            @"S1\04.mkv",@"S2\04.srt","Awajima S01E05-E06.mkv");
        var lib=Library.Scan(folder);
        Assert(lib.Tracks.Count(x=>x.VideoName.StartsWith("Awajima S01E01-"))==2,"sidecars without encoding tags");
        Assert(lib.Videos.First(x=>x.Episode==2).Group=="" && lib.Videos.First(x=>x.Episode==2).Uncertain,"conflicting release groups");
        Assert(lib.Videos.First(x=>x.Episode==3).Uncertain,"unknown tag flagged");
        Assert(lib.Tracks.Single(x=>x.Source.EndsWith("04.srt")).VideoName==Library.Decide,"season conflict");
        Assert(!lib.Videos.Single(x=>x.Source.Contains("E05")).Episode.HasValue,"combined episode not inferred");
        Assert(Library.Suggest(folder)=="Awajima Hyakkei","suggest search query");
        var other=Path.Combine(work,"Another");
        Add(other,"Film.1080p.LoliHouse.mkv","Test [1080p][BDRip][x265.OPUS].mkv");
        var files=Library.Scan(other).Videos;
        Assert(files.First().Group=="LoliHouse" && files.Last().Group=="","plain group vs technical attributes");
    }
    static void Conflicts()
    {
        var root=Path.Combine(work,"conflicts","Anime");
        Add(root,"A\\File.mkv","B\\File.mkv","File.mka","File.idx");
        var lib=Library.Scan(root);
        foreach(var v in lib.Videos) v.Number="S01E01";
        var track=lib.Tracks.First(x=>x.Kind=="外置音轨");
        Assert(track.VideoName==Library.Decide,"ambiguous MKA");
        Block(()=>Make(lib),"unresolved tracks");
        track.VideoName=lib.Videos[1].Source;
        Block(()=>Make(lib),"duplicate destinations");
        lib.Videos[1].Version="Encore.Ver";
        Assert(Make(lib).Rows.Any(x=>x.To.EndsWith(".Encore.Ver.mka")),"confirmed version follows video");
        lib.Tracks.First(x=>x.OrphanIdx).VideoName=lib.Videos[1].Source;
        Block(()=>Make(lib),"incomplete IDX");
        Block(()=>Plan.Valid("bad:name"),"forbidden characters");
        Block(()=>Plan.Valid(@"..\other"),"path traversal");
        Block(()=>Plan.Valid("nul.txt"),"reserved names");
    }
    static void Merge()
    {
        var root=Path.Combine(work,"merge","Sample S02");
        var target=Path.Combine(Path.GetDirectoryName(root),tv.Main+" (2021)");
        Add(root,@"S2\Sample S02E01.mkv",@"S2\Sample S02E01.chs.ass",@"S2\Sample S02E01.mka",
            "Sample S01E01.mkv","SPs\\NCOP.mkv","font.ttf","unmatched E99.mka");
        Add(target,@"S1\existing.mkv",@"SPs\NCOP.mkv","font.ttf");
        var lib=Library.Scan(root);
        foreach(var v in lib.Videos.Where(v=>!v.Keep)) v.Number=Episode.Key(v.Season.Value,v.Episode.Value);
        var plan=Make(lib);
        Assert(plan.Merge && plan.Rows[0].Action=="合并" && !plan.Rows[0].Move &&
            plan.Rows.Count(x=>x.Create)==1 && plan.Rows.Count(x=>x.Move)==4,"merge reuses S1 and creates S2");
        Assert(plan.Rows.Skip(1).Where(x=>!x.Move && !x.Create).All(x=>x.From==x.To),"merge preserves unmapped paths");
        Block(()=>new Run(plan).Apply(work),"no silent merge");
        var old=Path.Combine(target,@"S1\existing.mkv");
        File.AppendAllText(old,"updated");
        Block(()=>new Run(plan).Apply(work,approveMerge:true),"stale target snapshot before merge");
        plan=Make(lib);
        var run=new Run(plan);
        run.Apply(work,approveMerge:true);
        Assert(plan.Rows.Where(x=>x.Move).All(x=>File.Exists(x.To) && !File.Exists(x.From)) &&
            File.Exists(Path.Combine(root,@"SPs\NCOP.mkv")) && File.Exists(Path.Combine(root,"unmatched E99.mka")) &&
            File.ReadAllText(old).EndsWith("updated"),"merge files and leave existing resources untouched");
        run.Undo();
        Assert(plan.Rows.Where(x=>x.Move).All(x=>!File.Exists(x.To) && File.Exists(x.From)) &&
            File.ReadAllText(old).EndsWith("updated"),"merge undo affects incoming files only");
        plan=Make(lib);
        Block(()=>new Run(plan).Apply(work,n=>{if(n==2) throw new IOException("interrupted");},true),"merge interruption");
        plan.Verify(false);
        Assert(true,"merge rollback verifies both roots");
        var dest=plan.Rows.Single(c=>c.Move && c.Kind=="字幕").To;
        File.WriteAllText(dest,"precious");
        Block(()=>new Run(plan).Apply(work,approveMerge:true),"conflict between preview and execution");
        Block(()=>Make(lib),"existing subtitle blocks entire merge");
        Assert(File.ReadAllText(dest)=="precious" && plan.Rows.Where(x=>x.Move).All(x=>File.Exists(x.From)),"no overwrite or partial groups");
        var film=new Title{media_type="movie",title="Film",release_date="2021-01-01"};
        var raw=Path.Combine(work,"movieMerge","raw");
        var folder=Path.Combine(work,"movieMerge","Film (2021)");
        Add(raw,"source.mkv","source.ass","source.mka");
        Add(folder,"extra.txt");
        var movie=Plan.Build(Library.Scan(raw),film,new List<Episode>(),film.Main);
        Assert(movie.Merge && !movie.Rows.Any(x=>x.Create),"merge movie without seasons");
        var last=movie.Rows.Where(x=>x.Move).OrderBy(x=>x.Video??x.From).Last();
        Block(()=>new Run(movie).Apply(work,n=>{ if(n==1) File.WriteAllText(last.To,"concurrent"); },true),"collision during move");
        Assert(File.ReadAllText(last.To)=="concurrent" && movie.Rows.Where(x=>x.Move).All(x=>File.Exists(x.From)),
            "concurrent file preserved, earlier moves rolled back");
        var clash=Path.Combine(work,"dir-clash","new");
        Add(clash,"S01E01.mkv");
        Add(Path.Combine(work,"dir-clash",tv.Main+" (2021)"),"S1");
        lib=Library.Scan(clash); lib.Videos.Single().Number="S01E01";
        Block(()=>Make(lib),"file occupying season directory");
    }
    static void RomanizationAndOva()
    {
        var names=new AlternateNames{results=new[]{
            new AlternateName{iso_3166_1="JP",title="Yuru Camp△",type="romaji"},
            new AlternateName{iso_3166_1="JP",title="Yuru Camp 3",type="season 3"},
            new AlternateName{iso_3166_1="CN",title="Other"}
        }};
        Assert(names.Romanized().Single()=="Yuru Camp△","only Japanese romanizations for recognition");
        var root=Path.Combine(work,"ova","[Airota&VCB-Studio] Yuru Camp Season 3 [Ma10p_1080p]");
        var prefix="[Airota&VCB-Studio] Yuru Camp Season 3 ";
        var ova=prefix+"[OVA01][Ma10p_1080p][x265_flac]";
        Add(root,prefix+"[01].mkv",ova+".mkv",ova+".CHS.ass",ova+".mka",@"SPs\NCOP.mkv");
        var sub=Path.Combine(root,ova+".CHS.ass");
        var hit=new Title{media_type="tv",id=76075,name="摇曳露营△",first_air_date="2018-01-04",original_name="ゆるキャン△",
            English="Laid-Back Camp",Romanized=names.Romanized(),genre_ids=new[]{16}};
        var series=new Title{media_type="tv",id=hit.id,name=hit.Main,first_air_date=hit.Date,original_name=hit.Original,
            genres=new[]{new Genre{id=16}},overview="简介",seasons=new[]{new Season{season_number=0},new Season{season_number=3}}};
        var episodes=new List<Episode> {
            new Episode{season_number=0,episode_number=6,name="野活部的房间"},
            new Episode{season_number=0,episode_number=7,name="雨天露营△",overview="凛独自在雨中露营的原创故事"},
            new Episode{season_number=3,episode_number=1,name="下次去哪里呢"}
        };
        var planner=new AutoPlanner{Search=q=>new[]{hit,new Title{media_type="tv",English="Yuru Camp",genre_ids=new[]{18}}},
            Detail=h=>series,Episodes=(t,s)=>episodes.Where(e=>s.Any(a=>a.season_number==e.season_number)).ToList()};
        var header="Dialogue: 0,0:00:01.11,0:00:04.48,Default,,0,0,0,,";
        File.WriteAllText(sub,header+@"{\fad(1,2)}野活部的\N房间");
        var j=planner.Prepare(root);
        Assert(j.Ready && j.Plan.Target.EndsWith("摇曳露营△ (2018)") && j.Plan.Rows.Any(c=>c.To.Contains("S03E01.")),
            "romanization selects anime but uses TMDB main title "+j.Issue);
        Assert(j.Plan.Rows.Count(c=>c.To.Contains(@"S0\摇曳露营△ (2018)S00E06.Airota&VCB-Studio."))==3,"exact ASS title maps OVA, subtitle and MKA");
        File.WriteAllText(sub,header+"野生团     房间");
        j=planner.Prepare(root);
        Assert(!j.Ready && j.State=="待确认" && j.Data.Videos.Single(Specials.IsOva).Number=="S00E06","near title suggests, requires review");
        var suggested=j.Data.Videos.Single(Specials.IsOva);
        Assert(suggested.ReviewNotes.Contains("野生团 房间"),"show cue in review");
        var json=Path.Combine(work,"ova-plan.json");
        Plan.Build(j.Data,j.Match,j.Episodes,j.Match.Main).Export(json);
        Assert(!File.ReadAllText(json).Contains("野生团"),"subtitle sample excluded from exported plan");
        j.Data.Tracks.Single(t=>t.Kind=="字幕").VideoName=Library.Unmatched;
        Assert(Specials.SourcesChanged(j.Data,suggested),"recheck evidence on subtitle reassignment");
        File.WriteAllText(sub,header+"雨中露营");
        j=planner.Prepare(root);
        Assert(!j.Ready && j.Data.Videos.Single(Specials.IsOva).Number=="S00E07","overview suggestion independent of OVA number");
        File.WriteAllText(sub,header+"无关内容");
        j=planner.Prepare(root);
        Assert(!j.Ready && j.Data.Videos.Single(Specials.IsOva).Number==null,"no OVA fallback to release index");
        File.WriteAllText(sub,header+"野活部的房间");
        File.WriteAllText(Path.Combine(root,ova+".cht.srt"),"1\n00:00:02,000 --> 00:00:03,000\n雨天露营");
        j=planner.Prepare(root);
        Assert(!j.Ready && j.Data.Videos.Single(Specials.IsOva).Number==null,"conflicting subtitles require review");
        File.WriteAllText(sub,header.Replace("0:00:01.11","0:10:01.11")+"野活部的房间");
        j=planner.Prepare(root);
        Assert(j.Ready && j.Data.Videos.Single(Specials.IsOva).Number=="S00E07","SRT timestamps and ignore late ASS dialogue");
        var another=prefix+"[OAD02]";
        Add(root,another+".mkv");
        File.WriteAllText(Path.Combine(root,another+".vtt"),"WEBVTT\n\n00:00.000 --> 00:01.000\n<b>雨天露营</b>");
        j=planner.Prepare(root);
        Assert(!j.Ready && j.Data.Videos.Where(Specials.IsOva).All(v=>v.Number==null),"duplicate OAD/OVA suggestions cleared");
        var ambiguous=new AutoPlanner{Search=q=>new[]{hit,new Title{media_type="tv",id=334,Romanized=hit.Romanized}}};
        Assert(ambiguous.Prepare(root).Match==null,"ambiguous romanization never auto-selected");
    }
    static void Batch()
    {
        string root=Path.Combine(work,"batch");
        string a=Path.Combine(root,"[LoliHouse] Riverside S01");
        string b=Path.Combine(root,"[SweetSub&VCB-Studio] Film (2022)");
        string c=Path.Combine(root,"Riverside S02");
        string d=Path.Combine(root,"Unknown");
        Add(a,"Riverside S01E01-[1080p].mkv","Riverside S01E01.chs.ass","Riverside S01E01.mka",@"SPs\NCOP.mkv");
        Add(b,"Film (2022).mkv","Film (2022).mka");
        Add(c,"Riverside S02E01.mkv");
        Add(d,"Other.mkv");
        var animated=new Genre[]{new Genre{id=16}};
        var m=new Title {media_type="movie",id=42,title="测试电影",original_title="Film",release_date="2022-01-02",genres=animated,overview="简介"};
        var t=new Title {media_type="tv",id=40,name="测试剧集",original_name="Riverside",first_air_date="2021-01-02",genres=animated,overview="简介",
            seasons=new Season[]{new Season{season_number=1,episode_count=1},new Season{season_number=2,episode_count=2}}};
        var planner=new AutoPlanner {
            Search=q=>q=="Riverside"?new[]{t}:q=="Film"?new[]{m}:new Title[0],
            Detail=x=>x, Episodes=(x,seasons)=>eps.Where(e=>seasons.Any(s=>s.season_number==e.season_number)).ToList()
        };
        var jobs=new List<Job>();
        var roots=BatchPlans.NewRoots(new[]{a,b,c,d,a.ToUpperInvariant()},jobs);
        Assert(roots.Length==4,"deduplicate folder inputs");
        Block(()=>BatchPlans.NewRoots(new[]{root,a},jobs),"nested roots rejected");
        jobs.AddRange(roots.Select(planner.Prepare));
        Assert(jobs[0].Ready && jobs[0].Plan.Rows.Count(r=>r.Move && !r.Directory)==3,"automatic series and tracks "+jobs[0].Issue);
        Assert(jobs[1].Ready && !jobs[1].Plan.Rows.Any(r=>r.Create),"automatic movie");
        Assert(jobs[2].Ready && jobs[2].Plan.Missing.Count==1,"TMDB missing episodes");
        Assert(!jobs[3].Ready && !jobs[3].Failed && jobs[3].Hits.Length==0,"empty search isolated");
        BatchPlans.CheckConflicts(jobs);
        Assert(jobs.Count(x=>x.Ready)==1 && jobs[0].Conflict!=null && jobs[2].Conflict!=null,"collision blocks both plans");
        jobs.RemoveAt(2);
        BatchPlans.CheckConflicts(jobs);
        Assert(jobs.Count(x=>x.Ready)==2,"conflict removed");
        var old=jobs[0].Data.Videos.First().Group;
        jobs[0].Data.ForReview().Videos.First().Group="changed";
        Assert(jobs[0].Data.Videos.First().Group==old,"discard review does not change approved mapping");
        var ambiguous=new AutoPlanner{Search=q=>new[]{t,new Title{media_type="movie",original_title="Riverside",id=41}}};
        Assert(ambiguous.Prepare(a).State=="待确认","movie and TV ambiguity");
        var broken=new AutoPlanner {Search=q=>{throw new IOException("connection failed");}};
        Assert(broken.Prepare(a).Failed,"network error distinct from empty search");
        var irregular=Path.Combine(root,"test","Riverside S01");
        Add(irregular,"Riverside S01E13.mkv");
        Assert(planner.Prepare(irregular).State=="待确认","invalid season boundary");
        var mixed=Path.Combine(root,"mixed","Riverside S01");
        Add(mixed,"Other S01E01.mkv");
        Assert(planner.Prepare(mixed).State=="待确认","wrong video name");
        var contradictory=Path.Combine(root,"conflicting","Riverside S01");
        Add(contradictory,"Riverside S01E01 [02].mkv");
        Assert(planner.Prepare(contradictory).State=="待确认","contradictory episode markers");
        var versioned=Path.Combine(root,"versions","Riverside S01");
        Add(versioned,"Riverside S01E01 [v2].mkv");
        Assert(planner.Prepare(versioned).State=="待确认","unconfirmed edition marker");
        var attach=Path.Combine(root,"extras","Riverside S01");
        Add(attach,"Riverside S01E01.mkv","Other S01E01.ass");
        Assert(planner.Prepare(attach).State=="待确认","track ambiguity isolated");
        var multi=Path.Combine(root,"two","Riverside");
        Add(multi,@"S1\Riverside S01E01.mkv",@"S2\Riverside S02E02.mkv");
        var merged=planner.Prepare(multi);
        Assert(merged.Ready && merged.Plan.Rows.Count(x=>x.Kind=="季目录")==2,"multi-season plans");
        var path=Path.Combine(work,"naming-ui.txt");
        var app=new App(path);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var queue=(List<Job>)typeof(App).GetField("jobs",flags).GetValue(app);
        queue.AddRange(jobs);
        queue.Add(planner.Prepare(attach));
        queue.Add(planner.Prepare(irregular));
        Action<int> page=n=>typeof(App).GetMethod("Page",flags).Invoke(app,new object[]{n});
        page(0);
        // Keep the local test directory out of the public documentation screenshot.
        var details=(TextBox)app.Window.FindName("JobDetails");
        details.Text=details.Text.Replace(root,@"D:\Anime");
        Render(app.Window,"queue");
        var table=(DataGrid)app.Window.FindName("Jobs");
        table.SelectedIndex=0;
        typeof(App).GetMethod("Review",flags).Invoke(app,null);
        Assert(((DataGrid)app.Window.FindName("Videos")).Items.Count==2,"queue review uses own library");
        var previous=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try {
            typeof(App).GetMethod("Next",flags).Invoke(app,null);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while((bool)typeof(App).GetField("busy",flags).GetValue(app) && watch.ElapsedMilliseconds<5000) {
                app.Window.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                System.Threading.Thread.Sleep(5);
            }
            Assert(jobs[0].Manual && jobs[0].Ready && jobs[1].Ready && !jobs[1].Manual,"manual save updates only selected job");
            page(3);
            typeof(App).GetMethod("NamingSettings",flags).Invoke(app,new object[]{true});
            typeof(App).GetMethod("SetChecks",flags).Invoke(app,new object[]{NameParts.Resolution});
            typeof(App).GetMethod("ApplyNaming",flags).Invoke(app,null);
            watch.Restart();
            while((bool)typeof(App).GetField("busy",flags).GetValue(app) && watch.ElapsedMilliseconds<5000) {
                app.Window.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                System.Threading.Thread.Sleep(5);
            }
            var changes=(DataGrid)app.Window.FindName("Changes");
            Assert(changes.Items.Cast<Change>().Any(r=>r.To.EndsWith("S01E01.1080p.chs.ass")) &&
                Naming.Load(path)==NameParts.Resolution,"apply naming to live preview and persist");
            Assert(queue.Count(j=>j.Ready)==2 && jobs[0].Manual && !jobs[1].Manual,"rebuild keeps unrelated issues and manual matches");
            page(0);
            table.SelectedIndex=0;
            typeof(App).GetMethod("Review",flags).Invoke(app,null);
            var columns=((DataGrid)app.Window.FindName("Videos")).Columns.Select(c1=>c1.Header.ToString()).ToArray();
            Assert(columns.Contains("分辨率") && !columns.Contains("压制组"),"review shows only enabled fields");
        } finally { System.Threading.SynchronizationContext.SetSynchronizationContext(previous); }
        page(3);
        Assert(((DataGrid)app.Window.FindName("Changes")).Items.Count==jobs.Where(x=>x.Ready).Sum(x=>x.Plan.Rows.Count),"preview includes only ready jobs");
        Add(a,"unexpected.txt");
        foreach(var job in jobs.Where(x=>x.Ready).ToList()) BatchPlans.Execute(job,work);
        Assert(jobs[0].Failed && jobs[1].Done && Directory.Exists(d),"stale plan isolated during batch execution");
        jobs[1].Run.Undo();
        Assert(Directory.Exists(b),"independent undo");
    }
    static void ParentFolders()
    {
        string root=Path.Combine(work,"media");
        string a=Path.Combine(root,"TV","深海列车 (2025)");
        string b=Path.Combine(root,"TV","[LoliHouse] 云上车站 S01");
        string c=Path.Combine(root,"电影","[SweetSub] 月光来信 (2023)");
        Add(a,@"S1\01.mkv",@"S1\01.chs.ass",@"S2\01.mp4",@"SPs\NCOP.mkv",@"CDs\Music Video.mp4");
        Add(b,@"Season 01\01.mkv",@"Season 01\01.mka",@"Season 01\02.mkv",@"Fonts\font.ttf");
        Add(c,"Film.mkv","Film.chs.ass","Film.mka",@"SP\Trailer.mkv");
        Add(root,@"Empty\memo.txt",@"SPs\Menu.mkv",@"Subs\test.srt","预告片.mp4","其它.txt");
        var none=new Job[0];
        var found=Discovery.Find(root,true,none);
        Assert(found.Expanded && found.Choices.Count==3 && found.Choices.All(x=>x.Include),"parent import lists works only");
        Assert(new HashSet<string>(found.Choices.Select(x=>x.Root)).SetEquals(new[]{a,b,c}),"nested categories, seasons, SP and auxiliary folders");
        Assert(found.Choices.Single(x=>x.Root==a).Videos==2 && found.Choices.Single(x=>x.Root==c).Videos==1,
            "counts omit extras and attachments");
        Assert(found.Notices.Any(x=>x.Contains("散放")) && !found.Choices.Any(x=>x.Root==root),"loose files stay under parent");
        var automatic=Discovery.Find(root,false,none);
        Assert(automatic.Expanded && automatic.Choices.Count==3,"dragging parent detects collection");
        Assert(!Discovery.Find(a,false,none).Expanded && !Discovery.Find(b,false,none).Expanded &&
            !Discovery.Find(c,false,none).Expanded,"single series and movie still go to normal flow");
        Assert(Discovery.Find(a,true,none).Choices.Count==0,"explicit parent never imports seasons or itself");
        var repeat=Discovery.Find(root,true,new[]{new Job{Root=a}});
        Assert(repeat.Choices.Count==2 && repeat.Notices.Any(s=>s.Contains(a)),"skip existing jobs and import remaining siblings");
        var flat=Path.Combine(work,"flat");
        Add(flat,@"A\A.mkv",@"B\B.webm",@"C\第一季\01.ts",@"C\第二季\01.mkv",@"C\特典\OP.mkv");
        Assert(Discovery.Find(flat,false,none).Choices.Count==3,"flat folders and Chinese season names");
        var single=Path.Combine(work,"single");
        Add(single,@"Example\Example.mp4");
        Assert(Discovery.Find(single,true,none).Choices.Single().Root==Path.Combine(single,"Example"),"parent with one work");
        var release=Path.Combine(work,"Riverside");
        Add(release,@"[LoliHouse] Riverside S01\01.mkv",@"[LoliHouse] Riverside S02\01.mkv");
        Assert(!Discovery.Find(release,false,none).Expanded,"named release seasons stay together");
        try {
            Discovery.Find(root,true,none,()=>true);
            throw new Exception("cancel ignored");
        } catch(OperationCanceledException) { Assert(true,"cancel local scan"); }
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var app=new App(Path.Combine(work,"parent-ui.txt"));
        var win=app.Window;
        string display=@"D:\Anime";
        found.Notices[0]=found.Notices[0].Replace(root,display);
        typeof(App).GetMethod("ShowDiscovery",flags).Invoke(app,new object[]{display,found});
        Render(win,"parent");
        Assert(((ListBox)win.FindName("Discovered")).Items.Count==3 &&
            ((Button)win.FindName("ImportSelection")).IsEnabled,"selection panel with all works checked");
        foreach(var choice in found.Choices) choice.Include=false;
        typeof(App).GetMethod("CountChoices",flags).Invoke(app,null);
        Assert(!((Button)win.FindName("ImportSelection")).IsEnabled,"cannot submit empty selection");
        typeof(App).GetMethod("CloseDiscovery",flags).Invoke(app,null);
        Assert(((DataGrid)win.FindName("Jobs")).Items.Count==0 && File.Exists(Path.Combine(root,"预告片.mp4")),
            "cancel leaves queue and files unchanged");
        var large=Path.Combine(work,"large");
        for(int i=0;i<250;i++) Add(large,"作品 "+i+@"\S1\01.mkv");
        var bulk=Discovery.Find(large,false,none);
        Assert(bulk.Expanded && bulk.Choices.Count==250 &&
            BatchPlans.NewRoots(bulk.Choices.Select(choice=>choice.Root),none).Length==250,"250 distinct series roots");
        var fixture=Path.Combine(work,"end-to-end");
        Add(fixture,@"Film\Film.mkv",@"Film\Film.chs.ass",@"Film\Film.mka",@"Other\Other.mp4","library.nfo");
        var match=new Title{media_type="movie",id=1,title="示例电影",original_title="Film",release_date="2023-12-01",
            overview="简介",genres=new[]{new Genre{id=16}}};
        var planner=new AutoPlanner{Search=q=>new[]{match},Detail=x=>x};
        var selected=Discovery.Find(fixture,true,none).Choices.Single(x=>x.Label=="Film");
        var job=planner.Prepare(selected.Root);
        BatchPlans.Execute(job,work);
        Assert(job.Done && File.Exists(Path.Combine(fixture,@"示例电影 (2023)\示例电影 (2023).mka")) &&
            File.Exists(Path.Combine(fixture,@"Other\Other.mp4")) && File.Exists(Path.Combine(fixture,"library.nfo")),
            "selected film and sidecars move independently of parent and excluded siblings");
        job.Run.Undo();
        Assert(File.Exists(Path.Combine(fixture,@"Film\Film.chs.ass")) && Directory.Exists(fixture),"parent import undo");
    }
    static void NamingOptions()
    {
        string parent=Path.Combine(work,"naming");
        string folder=Path.Combine(parent,"[VCB-Studio] Sample [2160p][BDRip][x264 FLAC]");
        string stem="Sample S01E01.[1080p][x265.OPUS][10bit][HDR10+][23.976fps]";
        Add(folder,stem+".mkv",stem+".chs.ass",stem+".jpn.Commentary.mka",@"SPs\NCOP.mkv");
        var lib=Library.Scan(folder);
        var v=lib.Videos.Single(x=>!x.Keep);
        v.Number="S01E01";
        Assert(v.Episode==1 && !v.Uncertain && !v.ConflictingNumbers,"technical tags are not episode numbers");
        var job=new Job{Root=folder,Data=lib,Match=tv,Episodes=eps,ConfirmedMain=tv.Main,Manual=true};
        job.Rebuild(Naming.All);
        string suffix=".VCB-Studio.1080p.BDRip.x265.10bit.HDR10+.23.976fps.OPUS";
        Assert(job.Ready && job.Plan.Rows.Any(r=>r.To.EndsWith(suffix+".mkv")),"all fields, file overrides folder");
        Assert(job.Plan.Rows.Any(r=>r.To.EndsWith(suffix+".chs.ass")) &&
            job.Plan.Rows.Any(r=>r.To.EndsWith(suffix+".jpn.Commentary.mka")),"track and subtitle share fields");
        Assert(job.Plan.Rows.Any(r=>r.To.EndsWith(@"SPs\NCOP.mkv") && !r.Move),"retained SP untouched");
        job.Rebuild(NameParts.None);
        Assert(job.Plan.Rows.Any(r=>r.To.EndsWith("S01E01.mkv")) && v.Group=="VCB-Studio","omit all tags without losing source");
        job.Rebuild(NameParts.Resolution|NameParts.VideoCodec);
        Assert(job.Plan.Rows.Any(r=>r.To.EndsWith("S01E01.1080p.x265.mkv")) && job.Manual,"manual plan re-render");
        var clone=lib.ForReview();
        clone.Videos.Single(x=>!x.Keep).Tags["Resolution"]="720p";
        Assert(v.Tags["Resolution"]=="1080p","manual adjustments isolated from queue");
        job.Rebuild(Naming.All);
        BatchPlans.Execute(job,work);
        var saved=job.Plan;
        job.Rebuild(NameParts.None);
        Assert(job.Done && saved==job.Plan,"settings do not change completed jobs");
        var again=Library.Scan(saved.Target);
        var renamed=again.Videos.Single(x=>!x.Keep);
        renamed.Number="S01E01";
        Assert(!renamed.Uncertain && !Plan.Build(again,tv,eps,tv.Main,Naming.All).Rows.Any(x=>x.Move),
            "repeated scan keeps custom names");
        job.Run.Undo();
        var movie=new Title {media_type="movie",id=14,title="电影：测试",release_date="2022-01-10"};
        string film=Path.Combine(parent,"Movie [LoliHouse]");
        Add(film,"A [WEB-DL][H.265][1920x1080][AAC].mkv","B [WEB-DL][H.265][720p][AAC].mkv");
        var video=Library.Scan(film);
        var pair=new Job{Root=film,Data=video,Match=movie,Episodes=new List<Episode>(),ConfirmedMain=movie.Main};
        pair.Rebuild(NameParts.None);
        Assert(pair.Plan==null && pair.State=="待确认","omitted fields causing collisions block execution");
        pair.Rebuild(Naming.All);
        Assert(pair.Ready && pair.Plan.Rows.Any(x=>x.To.EndsWith("电影：测试 (2022).LoliHouse.1920x1080.WEB-DL.H.265.AAC.mkv")),
            "resolve collision, omit missing tags, movie stays in root");
        video.Videos[0].Tags["Resolution"]="720p / 1080p";
        pair.Rebuild(Naming.All);
        Assert(!pair.Ready && pair.Issue.Contains("分辨率"),"ambiguous selected tag needs review");
        var settings=Path.Combine(parent,"settings","naming.txt");
        Assert(Naming.Load(settings)==NameParts.Group,"legacy defaults");
        Naming.Save(settings,NameParts.VideoCodec|NameParts.AudioCodec);
        Assert(Naming.Load(settings)==(NameParts.VideoCodec|NameParts.AudioCodec),"persist selections");
        Naming.Save(settings,NameParts.None);
        Assert(Naming.Load(settings)==NameParts.None,"persist empty selection");
    }
    static void Credentials()
    {
        string file=Path.Combine(work,"test-settings","tmdb.dat");
        string initial=Guid.NewGuid().ToString("N"), next=Guid.NewGuid().ToString("N");
        var store=new TokenStore(file,()=>initial);
        Assert(!store.HasOverride && store.Read()==initial,"environment fallback");
        Block(()=>store.ValidateAndSave("  ",s=>{}),"empty token");
        Block(()=>store.ValidateAndSave(next+"\nheader",s=>{}),"invalid token characters");
        store.ValidateAndSave(" Bearer "+next+" ",s=>Assert(s==next,"normalized validation"));
        Assert(store.HasOverride && new TokenStore(file,()=>initial).Read()==next,"encrypted override persists");
        Assert(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains(next),"no plaintext storage");
        Block(()=>store.ValidateAndSave(initial,s=>{throw new IOException();}),"failed validation");
        Assert(store.Read()==next,"failed validation preserves current value");
        store.ValidateAndSave(initial,s=>{});
        Assert(store.HasOverride && store.Read()==initial,"replace override");
        File.WriteAllBytes(file,new byte[8]);
        Block(()=>store.Read(),"unreadable settings");
        store.Remove();
        Assert(!store.HasOverride && store.Read()==initial,"remove restores environment");
    }
    static void Render(Window win, string key)
    {
        var content=(FrameworkElement)win.Content;
        Size size=new Size(1100,710);
        content.Measure(size);
        content.Arrange(new Rect(size)); content.UpdateLayout();
        content.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        content.UpdateLayout();
        var bmp=new RenderTargetBitmap(1100,710,96,96,PixelFormats.Pbgra32);
        bmp.Render(content);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create("build\\"+key+".png")) encoder.Save(file);
    }
    static void Screen(Library lib, Plan plan)
    {
        new Application();
        var app=new App();
        var win=app.Window;
        Render(win,"import");
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var naming=typeof(App).GetMethod("NamingSettings",flags);
        naming.Invoke(app,new object[]{true});
        typeof(App).GetMethod("SetChecks",flags).Invoke(app,new object[]{Naming.All});
        Render(win,"naming");
        Assert(((TextBlock)win.FindName("NameSample")).Text==Naming.Example(Naming.All),"live preview");
        naming.Invoke(app,new object[]{false});
        var settings=typeof(App).GetMethod("TokenSettings",flags);
        settings.Invoke(app,new object[]{true});
        Render(win,"token");
        var input=(PasswordBox)win.FindName("TokenInput");
        var save=(Button)win.FindName("SaveToken");
        Assert(input.Password.Length==0 && !save.IsEnabled,"settings never prefill secret");
        input.Password=Guid.NewGuid().ToString("N");
        Assert(save.IsEnabled,"enable save on input");
        settings.Invoke(app,new object[]{false});
        Assert(input.Password.Length==0 && !save.IsEnabled,"clear on closing settings");
        Action<string,object> set=(key,obj)=>typeof(App).GetField(key,flags).SetValue(app,obj);
        Action<int> page=n=>typeof(App).GetMethod("Page",flags).Invoke(app,new object[]{n});
        set("library",lib); set("episodes",eps); set("title",tv);
        ((List<Job>)typeof(App).GetField("jobs",flags).GetValue(app)).Add(new Job{Root=lib.Root,Plan=plan,Data=lib,Match=tv});
        page(1); Render(win,"metadata");
        typeof(App).GetMethod("SetupTables",flags).Invoke(app,null);
        page(2); Render(win,"mapping");
        typeof(App).GetMethod("Switch",flags).Invoke(app,new object[]{true});
        Render(win,"tracks");
        page(3); Render(win,"preview");
        Assert(((DataGrid)win.FindName("Changes")).Items.Count==plan.Rows.Count,"offline WPF views");
    }
    [STAThread]
    public static int Main(string[] args)
    {
        try {
            if(args.Length>0 && args[0]=="online") {
                Tmdb.Validate(TokenStore.Current.Read());
                Assert(true,"TMDB token validation");
                var movies=Tmdb.Search("千与千寻");
                Assert(movies.Any(x=>!x.Tv),"TMDB search");
                var movie=Tmdb.Detail(movies.First(x=>!x.Tv));
                Assert(movie.Year.Length==4,"TMDB movie details");
                var series=Tmdb.Search("葬送的芙莉莲").First(x=>x.Tv);
                var t=Tmdb.Detail(series);
                Assert(Tmdb.Episodes(t,t.seasons.Where(x=>x.season_number==1).ToArray()).Count>0,"TMDB series and episodes");
                work=Path.Combine(Path.GetTempPath(),"AnimeRenamer-Tests-"+Guid.NewGuid().ToString("N"));
                string film=Path.Combine(work,"千与千寻 (2001)");
                string show=Path.Combine(work,"葬送的芙莉莲 S01");
                Add(film,"千与千寻 (2001).mkv");
                Add(show,"葬送的芙莉莲 S01E01.mkv","葬送的芙莉莲 S01E01.chs.ass");
                var planner=new AutoPlanner();
                var children=Discovery.Find(work,true,new Job[0]).Choices;
                Assert(children.Count==2,"discover movie and series under one parent");
                var movieJob=planner.Prepare(children.Single(x=>x.Root==film).Root);
                var showJob=planner.Prepare(children.Single(x=>x.Root==show).Root);
                Assert(movieJob.State=="无需改名","TMDB canonical movie "+movieJob.State);
                string raw=Path.Combine(work,"raw","[BDRip] 千与千寻 (2001)");
                Add(raw,"千与千寻 (2001) [1080p].mkv");
                var renamed=planner.Prepare(raw);
                Assert(renamed.Ready,"TMDB automatic movie "+renamed.Issue);
                Assert(showJob.Ready,"TMDB automatic series "+showJob.Issue);
                return 0;
            }
            work=Path.Combine(Path.GetTempPath(),"AnimeRenamer-Tests-"+Guid.NewGuid().ToString("N"));
            Series(); Movie(); Conflicts(); Parsing(); Batch(); NamingOptions(); ParentFolders(); Merge(); RomanizationAndOva();
            if(args.Length==0) Credentials();
            return 0;
        } catch(Exception ex) { Console.Error.WriteLine(ex.ToString()); return 1; }
        finally {
            if(work!=null && Path.GetDirectoryName(Path.GetFullPath(work))==Path.GetTempPath().TrimEnd('\\') &&
                Path.GetFileName(work).StartsWith("AnimeRenamer-Tests-") && Directory.Exists(work))
                Directory.Delete(work,true);
        }
    }
}
