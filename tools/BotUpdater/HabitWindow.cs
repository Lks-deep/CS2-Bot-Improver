using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class HabitWindow : Panel
    {
        private readonly string folder, settingsPath;
        private readonly ComboBox clips = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly CheckBox record = new StudioCheckBox { Text = "自动录制我的游戏操作" }, apply = new StudioCheckBox { Text = "允许人机学习录制内容" };
        private readonly CheckBox freeze = new StudioCheckBox { Text = "录制并复刻我的准备动作" };
        private readonly CheckBox testBot = new StudioCheckBox { Text = "启用专属测试人机" };
        private readonly TextBox testName = new TextBox();
        private readonly Label testBotNotice = StudioTheme.Help("打开后，名字匹配的 BOT 只执行你的原始录制。没有可用录制时原地等待。");
        private readonly ToolTip help = new ToolTip();
        private readonly StudioScrubber timeline = new StudioScrubber();
        private readonly Panel plot = new StudioCard();
        private readonly Label detail = StudioTheme.Label("",10);
        private readonly Label libraryNotice = StudioTheme.Help("完成本地对局后点击刷新，选择片段查看录制内容。");
        private readonly Label[] keys = new Label[8];
        private static readonly int[] masks = {8,512,16,1024,4,2,65536,1};
        private readonly Timer timer = new Timer { Interval = 30 };
        private readonly List<int> stops = new List<int>();
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Button play = StudioTheme.Button("播放");
        private readonly List<Frame> frames = new List<Frame>();
        private int initial;

        private sealed class Frame
        {
            public float Time,X,Y,Pitch,Yaw,Speed,DX,DY,MouseX,MouseY;
            public int Gun;
            public ulong Buttons;
            public bool Mouse;
        }

        public HabitWindow(string game)
        {
            settingsPath = Path.Combine(game, StudioSettings.PathInGame);
            folder = Path.Combine(Path.GetDirectoryName(settingsPath), "habits");
            Font = StudioTheme.Type(10); BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text;
            var stack = new StudioStack();
            Controls.Add(stack);
            var settings = stack.AddSection("录制与学习", "", 184);
            var saved = StudioSettings.Load(settingsPath);
            record.Checked = saved.RecordHabits; apply.Checked = saved.ApplyHabits; freeze.Checked = saved.FreezeHabits;
            AddOption(settings, record, 42, "保存走位、视角和按键。每张地图最多自动录 48 段。");
            AddOption(settings, apply, 76, "打开后，同出生位的人机会优先复刻你的路线和视角；没有录到的位置自动按站位分路。");
            AddOption(settings, freeze, 110, "录下倒计时的转头、切枪、蹲起和检视，由队友人机按错开的时间模仿。");
            var save = StudioTheme.Button("保存开关", true);
            StudioTheme.Put(settings, save, 0, 147, 112, 29);
            save.Click += delegate {
                if (!File.Exists(Path.Combine(game,"gameinfo.gi"))) { StudioLocale.Message(this,"请先创建 Studio 独立游戏副本。"); return; }
                try {
                    var value = StudioSettings.Load(settingsPath);
                    value.RecordHabits = record.Checked; value.ApplyHabits = apply.Checked; value.FreezeHabits = freeze.Checked;
                    value.MigrateLearningRoutes();
                    StudioSettings.SaveFile(settingsPath,StudioSettings.Serialize(value));
                    libraryNotice.Text = "录制开关已保存，下回合载入。";
                    save.Text = "已保存";
                } catch(Exception ex) { StudioLocale.Message(this,ex.Message); }
            };
            record.CheckedChanged += delegate { save.Text = "保存开关"; };
            apply.CheckedChanged += delegate { save.Text = "保存开关"; };
            freeze.CheckedChanged += delegate { save.Text = "保存开关"; };
            StudioTheme.Stretch(settings,w => save.Left = w - 130);
            var test = stack.AddSection("专属测试人机 · 1:1 原始回放", "填游戏里显示的人机名。启用后，它只在找到同地图、同阵营、同出生位的完整录制时，逐帧复刻你的视角、走位、切枪和道具，并补齐录制同款装备；没有匹配录制时原地等待。", 196);
            testBot.Checked = saved.TestBotEnabled; testName.Text = saved.TestBotName;
            StudioTheme.Put(test, testBot, 18, 94, 220, 24);
            var testLabel = StudioTheme.Label("游戏内人机名", 10);
            StudioTheme.Put(test, testLabel, 18, 128, 132, 26);
            StudioTheme.Put(test, testName, 154, 124, 180, 28);
            help.SetToolTip(testName, StudioLocale.Display("填写游戏计分板里显示的人机名字，例如 donk。"));
            var saveTest = StudioTheme.Button("保存测试人机", true);
            StudioTheme.Put(test, saveTest, 320, 124, 132, 30);
            StudioTheme.Put(test, testBotNotice, 18, 160, 420, 24);
            StudioTheme.Stretch(test, w => { testName.Width = Math.Max(120, w - 350); saveTest.Left = w - 142; testBotNotice.Width = w - 36; });
            saveTest.Click += delegate {
                if (!File.Exists(Path.Combine(game, "gameinfo.gi"))) { StudioLocale.Message(this, "请先创建 Studio 独立游戏副本。"); return; }
                string name = (testName.Text ?? "").Trim();
                if (name.Length == 0 || name.Length > 64) { StudioLocale.Message(this, "人机名字不能为空，最多 64 个字符。"); return; }
                try {
                    var value = StudioSettings.Load(settingsPath);
                    value.TestBotEnabled = testBot.Checked; value.TestBotName = name;
                    StudioSettings.SaveFile(settingsPath, StudioSettings.Serialize(value));
                    testBotNotice.Text = "测试人机设置已保存，下回合载入。";
                    saveTest.Text = "已保存";
                } catch (Exception ex) { StudioLocale.Message(this, ex.Message, "测试人机设置保存失败"); }
            };
            testBot.CheckedChanged += delegate { saveTest.Text = "保存测试人机"; };
            testName.TextChanged += delegate { saveTest.Text = "保存测试人机"; };
            var library = stack.AddSection("录制片段和游戏指令", "", 161);
            StudioTheme.Put(library,libraryNotice,18,41,350,22);
            StudioTheme.Put(library,clips,18,65,320,25);
            clips.AccessibleName = StudioLocale.Display("选择要查看的录制");
            help.SetToolTip(clips, StudioLocale.Display("挑选一段已经录好的操作。下面会显示这段录制的走位、视角和按键轨迹。"));
            var refresh = AddButton(library,"刷新片段",0,63,104,Reload);
            var replay = AddButton(library,"让人机复刻",18,101,124,CopyPlayback,true);
            var learning = AddButton(library,"看学习结果",150,101,124,delegate { CopyCommand("css_habit"); });
            var stop = AddButton(library,"停止人机复刻",282,101,124,StopCommand);
            var once = AddButton(library,"只录一段",414,101,124,delegate { CopyCommand("css_habit once"); });
            var consoleHelp = StudioTheme.Help("这些按钮会复制指令。切回游戏，打开开发者控制台粘贴后按回车。");
            StudioTheme.Put(library,consoleHelp,18,134,410,21);
            help.SetToolTip(replay, StudioLocale.Display("已阵亡时选择录制，复制指令到游戏，然后观战队聊里点名的人机。"));
            help.SetToolTip(learning, StudioLocale.Display("查看本局用了多少段录制、匹配到了几个人机和它们实际做了多少帧。"));
            help.SetToolTip(stop, StudioLocale.Display("提前结束你刚才手动开始的人机复刻。"));
            help.SetToolTip(once, StudioLocale.Display("录下当前或下一段存活时的操作，录完一段后停止。"));
            StudioTheme.Stretch(library,w => { refresh.Left = w-122; clips.Width = w-152; libraryNotice.Width = consoleHelp.Width = w-36; });

            var viewer = stack.AddSection("操作轨迹", "", 357);
            string[] names = {"W","A","S","D","蹲","跳","静步","开火"};
            var nextStop = AddButton(viewer,"下一个急停",0,45,136,delegate {
                int at=stops.FindIndex(i=>i>timeline.Value);
                if(stops.Count==0){ detail.Text="这段录制里没有检测到左右移动后迅速停下的动作。"; return; }
                Pause(); timeline.Value=stops[at<0?0:at]; Display();
            });
            for (int i=0; i<keys.Length; i++) {
                keys[i] = StudioTheme.Label(names[i], 11, true);
                keys[i].TextAlign = ContentAlignment.MiddleCenter;
                StudioTheme.Put(viewer,keys[i],18+i*54,45,47,32);
            }
            plot.BackColor = StudioTheme.Canvas;
            StudioTheme.Put(viewer,plot,18,85,480,170); plot.Paint += Draw;
            StudioTheme.Put(viewer,timeline,18,261,480,32);
            timeline.AccessibleName = StudioLocale.Display("选择录制中的时间");
            help.SetToolTip(timeline, StudioLocale.Display("拖动时间轴，可以看录制到某一刻按了什么键、人在往哪走、准星朝哪。"));
            StudioTheme.Put(viewer,play,18,299,90,30); play.Click += delegate {
                if(timer.Enabled){ Pause(); return; }
                if(frames.Count<2)return;
                if(timeline.Value == timeline.Maximum) timeline.Value=0;
                initial=timeline.Value; clock.Restart(); timer.Start(); play.Text="暂停";
            };
            stack.AddSection("怎么让人机按你的开局走", "到「战术与身法」选择「模仿玩家路线」，并在此页允许学习。游戏会找同地图、同阵营、同出生位置的录制。", 93);
            detail.AutoEllipsis = false;
            detail.TextAlign = ContentAlignment.TopLeft;
            StudioTheme.Put(viewer,detail,120,296,320,58);
            StudioTheme.Stretch(viewer,w => {
                nextStop.Left = w - 154;
                plot.Width = timeline.Width = w - 36;
                detail.Width = w - 138;
                plot.Invalidate();
            });
            timeline.Scroll += delegate { Pause(); Display(); };
            timer.Tick += delegate {
                if(frames.Count==0){Pause();return;}
                double time = frames[initial].Time + clock.Elapsed.TotalSeconds;
                int i=timeline.Value;
                while(i<frames.Count-1 && frames[i+1].Time<=time)i++;
                timeline.Value=i; Display(); if(i==frames.Count-1) Pause();
            };
            clips.SelectedIndexChanged += delegate { ReadClip(); };
            Reload();
        }

        private void AddOption(Control parent, CheckBox input, int top, string description)
        {
            StudioTheme.Put(parent, input, 18, top, 260, 25);
            var note = StudioTheme.Help(description);
            StudioTheme.Put(parent, note, 282, top + 3, 280, 31);
            StudioTheme.Stretch(parent, width => note.Width = Math.Max(1, width - 300));
            input.AccessibleDescription = StudioLocale.Display(description);
            help.SetToolTip(input, input.AccessibleDescription);
        }
        private void CopyPlayback()
        {
            string name = clips.SelectedItem as string;
            if (name == null || !File.Exists(Path.Combine(folder,name + ".br")))
            {
                detail.Text = "需要同名的 .br 原始录制。请打开自动录制，打完一段路线再刷新。";
                libraryNotice.Text = "找不到原始录制，请打开自动录制并打完一段路线。";
                return;
            }
            if (name.Any(c => !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-')))
            {
                detail.Text = "录制文件名只能含英文字母、数字、横线和下划线。";
                libraryNotice.Text = detail.Text;
                return;
            }
            CopyCommand("css_habit_replay " + name);
        }

        private void StopCommand() { CopyCommand("css_habit_replay stop"); }

        private void CopyCommand(string command)
        {
            try
            {
                Pause();
                Clipboard.SetText(command);
                libraryNotice.Text = "已复制指令，请粘贴到游戏控制台。";
                string guidance = command=="css_habit" ? "对局中粘贴到控制台，查看匹配人数、实跑帧数和最近结果。" :
                    command=="css_habit once" ? "粘贴到控制台后录当前或下一段存活的正式回合，录一段后停止。" :
                    command=="css_habit_replay stop" ? "粘贴到控制台即可停止手动回放。" :
                    "正式回合阵亡后粘贴，看聊天里点名的 BOT。";
                detail.Text = guidance + "\n" + command;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                detail.Text = "剪贴板暂时忙，请再点一次。";
                libraryNotice.Text = detail.Text;
            }
        }

        private Button AddButton(Control parent,string title,int x,int y,int width,Action action,bool primary=false)
        {
            var b=StudioTheme.Button(title,primary); StudioTheme.Put(parent,b,x,y,width,34); b.Click+=delegate {action();};
            return b;
        }
        private void Reload()
        {
            string previous = clips.SelectedItem as string;
            clips.Items.Clear();
            if(Directory.Exists(folder)) clips.Items.AddRange(Directory.GetFiles(folder,"*.csv")
                .Select(Path.GetFileNameWithoutExtension).OrderByDescending(n=>n).ToArray());
            if(clips.Items.Count>0) clips.SelectedIndex = previous!=null && clips.Items.Contains(previous)?clips.Items.IndexOf(previous):0;
            else ReadClip();
            libraryNotice.Text = clips.Items.Count == 0 ? "暂无录制。开启自动录制并完成本地对局。" : "已找到 " + clips.Items.Count + " 段录制，选择片段查看内容。";
        }
        internal void Pause(){ timer.Stop(); clock.Reset(); play.Text="播放"; }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { Pause(); timer.Dispose(); help.Dispose(); }
            base.Dispose(disposing);
        }
        private static float Number(string[] row,int index) { return float.Parse(row[index],CultureInfo.InvariantCulture); }
        private void ReadClip()
        {
            Pause(); frames.Clear(); stops.Clear(); timeline.Value=0; float mx=0,my=0;
            try {
                if(clips.SelectedItem!=null) foreach(var line in File.ReadLines(Path.Combine(folder,clips.SelectedItem+".csv")).Skip(1).Take(4096)){
                    var a=line.Split(','); bool mouse=a[10]=="1";
                    float dx=Number(a,8),dy=Number(a,9);
                    if(mouse){mx+=dx;my+=dy;}
                    frames.Add(new Frame {Time=Number(a,0),X=Number(a,1),Y=Number(a,2),Pitch=Number(a,4),Yaw=Number(a,5),
                        Speed=Number(a,6),Buttons=ulong.Parse(a[7],CultureInfo.InvariantCulture),DX=dx,DY=dy,MouseX=mx,MouseY=my,
                        Mouse=mouse,Gun=(int)Number(a,11)});
                }
            } catch(Exception ex){frames.Clear();StudioLocale.Message(this,ex.Message,"读取录制");}
            for(int i=1; i<frames.Count; i++)
            {
                if(frames[i].Speed>48 || frames[i-1].Speed<=48)continue;
                for(int j=i-1; j>=0 && frames[i].Time-frames[j].Time<=0.22f; j--)
                    if(frames[j].Speed>100 && (frames[j].Buttons & (512UL|1024UL))!=0)
                    { stops.Add(i); break; }
            }
            timeline.Maximum=Math.Max(0,frames.Count-1); Display();
        }
        private void Display()
        {
            Frame f=frames.Count==0?null:frames[timeline.Value];
            for(int i=0;i<keys.Length;i++){
                bool held=f!=null && (f.Buttons & (ulong)masks[i])!=0;
                keys[i].BackColor=held?StudioTheme.Accent:StudioTheme.Control;
                keys[i].ForeColor=held?StudioTheme.Canvas:StudioTheme.Text;
            }
            detail.Text=f==null?StudioLocale.Display("开启录制后打一个本地回合，点击刷新片段。"):
                string.Format(StudioLocale.Display("{0:F2} 秒    移动速度 {1:F0} 地图单位/秒    武器 #{2}\n视角上下 {3:F1}°    左右朝向 {4:F1}°    鼠标移动量 {5}"),
                f.Time,f.Speed,f.Gun,f.Pitch,f.Yaw,f.Mouse?string.Format("({0}, {1})",f.DX,f.DY):StudioLocale.Display("本帧未提供"));
            plot.Invalidate();
        }
        private void Draw(object sender,PaintEventArgs ev)
        {
            Graphics g=ev.Graphics;
            int middle=plot.Width / 2;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var grid=new Pen(StudioTheme.Border))
            {
                g.DrawLine(grid,middle,0,middle,plot.Height);
                for (int col=0;col<2;col++)
                {
                    int x=col*middle;
                    for (int i=1;i<5;i++) g.DrawLine(grid,x+8,35+i*(plot.Height-45)/5,x+middle-8,35+i*(plot.Height-45)/5);
                    for (int i=1;i<5;i++) g.DrawLine(grid,x+i*middle/5,35,x+i*middle/5,plot.Height-10);
                }
            }
            using(var ink=new SolidBrush(StudioTheme.Text)) {
                g.DrawString(StudioLocale.Display("走位与准心朝向"),Font,ink,12,8);
                g.DrawString(StudioLocale.Display("鼠标轨迹 · 最近 1 秒"),Font,ink,middle+12,8);
            }
            if(frames.Count==0)
            {
                TextRenderer.DrawText(g,StudioLocale.Display("等待录制片段"),Font,new Rectangle(0,40,middle,plot.Height-40),StudioTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g,StudioLocale.Display("暂无鼠标数据"),Font,new Rectangle(middle,40,middle,plot.Height-40),StudioTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                return;
            }
            int end=timeline.Value,start=end;
            while(start>0 && frames[end].Time-frames[start-1].Time<=1)start--;
            DrawTrail(g,start,end,false); DrawTrail(g,start,end,true);
        }
        private void DrawTrail(Graphics g,int start,int end,bool mouse)
        {
            Frame current=frames[end];
            var points=new List<PointF>();float extent=1;
            for(int i=start;i<=end;i++){
                var f=frames[i];
                float x=mouse?f.MouseX-current.MouseX:f.X-current.X;
                float y=mouse?f.MouseY-current.MouseY:current.Y-f.Y;
                points.Add(new PointF(x,y));extent=Math.Max(extent,Math.Max(Math.Abs(x),Math.Abs(y)));
            }
            float scale=Math.Min(mouse?2f:1f,Math.Min(plot.Width/4f-14, (plot.Height-43)/2f-8)/extent);
            int cx=mouse?plot.Width*3/4:plot.Width/4,cy=(plot.Height+35)/2;
            var scaled=points.Select(p=>new PointF(cx+p.X*scale,cy+p.Y*scale)).ToArray();
            using(var pen=new Pen(StudioTheme.Accent,2)){
                if(scaled.Length>1)g.DrawLines(pen,scaled);
                g.DrawEllipse(pen,cx-3,cy-3,6,6);
                if(!mouse){
                    double yaw=current.Yaw*Math.PI/180;
                    pen.Color=StudioTheme.Alert;
                    g.DrawLine(pen,cx,cy,cx+(float)Math.Cos(yaw)*25,cy-(float)Math.Sin(yaw)*25);
                }
            }
        }
    }
}
