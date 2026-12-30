using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed partial class CoopWindow
{
    static readonly Color Ink=Color.FromArgb(11,42,62), Teal=Color.FromArgb(0,103,116);
    static readonly Color Muted=Color.FromArgb(54,83,100), Rail=Color.FromArgb(7,35,55);
    readonly Button useMine=new Button(), vortex=new Button(), rescan=new Button(), browse=new Button();
    readonly Button[] tabs={new Button(),new Button(),new Button(),new Button(),new Button()};
    readonly Label caption=new Label(), modStatus=new Label(), pathLabel=new Label(), setupInfo=new Label();
    readonly Label heading=new Label(), hint=new Label(), lower=new Label(), modsHint=new Label(), versionLabel=new Label();
    readonly TextBox inventory=new TextBox();
    readonly Button expand=new Button();
    bool expanded;
    int page;
    const int ClientW=918,ClientH=584,Content=237,Wide=648,Half=315;
    static readonly Color Ice=Color.FromArgb(240,247,250), IceEdge=Color.FromArgb(210,226,233);
    static readonly Color Aqua=Color.FromArgb(104,239,222);
    readonly Label playHelp=new Label();
    readonly Button goMods=new Button(), nextAction=new Button();
    readonly Button steamFriends=new Button();
    // Keep an explicitly shared custom pack. A guest-only selection should
    // not silently become the player's host pack.
    bool RestoreBeforeHosting {get{return selected && !VortexSelected && (standard || !sharing);}}
    bool showPlay;
    static readonly string[] pages={"Play","Mods","Setup","Settings","Console"};
    string[] profiles;
    string[] deployment={"Checking Vortex…","","none","local"};
    bool VortexSelected {get{return deployment.Length>3 && deployment[3]=="vortex";}}
    bool VortexChanged {get{return VortexSelected && deployment[2]=="changed";}}
    bool ReviewIcons {get{return VortexSelected && deployment.Length>4 && deployment[4]=="review";}}
    bool AutomaticPack {get{return profiles!=null && profiles.Length>6 && profiles[6]=="auto";}}

    void ReadProfiles()
    {
        profiles=Unified.Status();
        try {deployment=Unified.ScanVortex();}
        catch(Exception ex)
        {
            // A broken deployment cannot silently validate an old Vortex selection.
            bool selectedVortex=profiles.Length>4 && profiles[4]=="vortex";
            deployment=new[]{"Couldn't read the Vortex deployment.",ex.Message,
                selectedVortex?"changed":"none",selectedVortex?"vortex":"local"};
        }
    }

    void ButtonStyle(Button b,bool primary)
    {
        b.FlatStyle=FlatStyle.Flat;
        b.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(136,169,185);
        b.FlatAppearance.BorderSize=1;
        b.BackColor=primary?Teal:Color.White;
        b.ForeColor=primary?Color.White:Ink;
        b.Cursor=Cursors.Hand;
        b.UseVisualStyleBackColor=false;
        b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(0,84,100):Color.FromArgb(226,247,248);
        b.FlatAppearance.MouseDownBackColor=primary?Ink:IceEdge;
        b.Font=new Font(Font.FontFamily,primary?11.5f:10.5f,FontStyle.Bold);
        b.EnabledChanged+=delegate
        {
            b.BackColor=b.Enabled?(primary?Teal:Color.White):Color.FromArgb(229,237,240);
            b.FlatAppearance.BorderColor=b.Enabled?(primary?Teal:Color.FromArgb(136,169,185)):IceEdge;
        };
    }

    static void LabelStyle(Label label,Color background)
    {
        label.UseMnemonic=false;
        label.BackColor=background;
        label.ForeColor=Muted;
    }

    void BuildDashboard()
    {
        SuspendLayout();
        ClientSize=new Size(ClientW,ClientH);
        DoubleBuffered=true;
        BackColor=Ice;
        ForeColor=Ink;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        ShowIcon=false;
        var brand=new Label();
        Add(brand,"Below Zero",19,68,181,38);
        brand.Font=new Font(Font.FontFamily,20,FontStyle.Bold);
        brand.ForeColor=Color.White;
        brand.BackColor=Rail;
        var sub=new Label();
        Add(sub,"C O – O P",22,107,150,26);
        sub.BackColor=Rail;
        sub.ForeColor=Aqua;
        sub.Font=new Font(Font,FontStyle.Bold);
        for(int i=0;i<tabs.Length;i++)
        {
            int target=i;
            var tab=tabs[i];
            Add(tab,pages[i],12,156+i*50,177,45);
            tab.TextAlign=ContentAlignment.MiddleLeft;
            tab.Padding=new Padding(44,0,0,0);
            tab.Cursor=Cursors.Hand;
            tab.FlatStyle=FlatStyle.Flat;
            tab.FlatAppearance.BorderSize=0;
            tab.FlatAppearance.MouseOverBackColor=Color.FromArgb(21,76,96);
            tab.FlatAppearance.MouseDownBackColor=Teal;
            tab.Font=new Font(Font.FontFamily,11.75f,FontStyle.Bold);
            tab.Click+=delegate {page=target;UpdatePage();};
            tab.Paint+=delegate(object sender,PaintEventArgs e)
            {
                DrawTab(e.Graphics,tab,target);
            };
        }
        Add(versionLabel,"Launcher "+Unified.Release+"\r\nBZ MP 3.0.5",22,490,169,85);
        versionLabel.BackColor=Rail;
        versionLabel.ForeColor=Color.FromArgb(185,217,228);
        versionLabel.Font=new Font(Font.FontFamily,10);

        Add(caption,"",Content,23,Wide,25);
        caption.ForeColor=Teal;
        caption.Font=new Font(Font.FontFamily,10,FontStyle.Bold);
        Add(state,"Checking your installation…",Content-3,53,Wide+3,49);
        Emphasis(state,22);
        state.AccessibleDescription="Current co-op status";
        Add(network,"",Content,106,Wide,30);
        network.ForeColor=Muted;

        Add(playHelp,"Host a world or join a Steam friend from the Multiplayer menu in Below Zero.",Content+29,185,305,81);
        LabelStyle(playHelp,Color.White);
        playHelp.Font=new Font(Font.FontFamily,12);
        playHelp.TextAlign=ContentAlignment.MiddleLeft;
        Add(detail,"",Content,152,Wide,152);
        detail.UseMnemonic=false;
        detail.ForeColor=Muted;
        detail.Font=new Font(Font.FontFamily,11.25f);
        Add(play,"&Play Below Zero",Content+19,323,Half-38,53);
        // Replace a disabled play button with a way to resolve the current state.
        Add(nextAction,"",Content+19,323,Half-38,53);
        ButtonStyle(nextAction,true);
        nextAction.Click+=delegate
        {
            page=wasRunning?3:1;
            UpdatePage();
            tabs[page].Focus();
        };
        Add(useMine,"Use &my mods",Content+299,519,165,41);
        useMine.AccessibleDescription="Switch back to your own mods and keep the downloaded pack for later.";
        useMine.Click+=delegate
        {
            if(showPlay && RestoreBeforeHosting && !busy && !Running())Change("restoreHost");
        };
        Add(steamFriends,"Open &Steam Friends",Content+443,425,205,44);
        ButtonStyle(steamFriends,false);
        steamFriends.Click+=delegate
        {
            if(!showPlay || busy)return;
            try {Process.Start(new ProcessStartInfo("steam://open/friends/"){UseShellExecute=true});}
            catch { Error("Couldn't open Steam Friends. Open Steam and choose Friends & Chat."); }
        };
        Add(profile,"",Content,521,461,37);
        profile.ForeColor=Muted;
        Add(goMods,"Manage mods",Content+479,519,169,41);
        goMods.Click+=delegate{page=1;UpdatePage();tabs[1].Focus();};
        Add(repair,"&Repair network",Content+Half+37,323,Half-38,53);
        Add(hint,"",Content,419,Wide,86);
        hint.ForeColor=Muted;

        Add(heading,"",Content-3,53,Wide+3,49);
        Emphasis(heading,21);
        Add(modStatus,"",Content,106,Wide-155,64);
        modStatus.ForeColor=Muted;
        modStatus.UseMnemonic=false;
        Add(expand,"View full &list",Content+Wide-146,109,146,42);
        ButtonStyle(expand,false);
        expand.Click+=delegate {expanded=!expanded;UpdatePage();};
        Add(inventory,"",Content,176,Wide,199);
        inventory.Multiline=true;
        inventory.ReadOnly=true;
        inventory.BorderStyle=BorderStyle.FixedSingle;
        inventory.ScrollBars=ScrollBars.Vertical;
        inventory.BackColor=Color.White;
        inventory.ForeColor=Ink;
        inventory.AccessibleName="Mods and compatibility";
        Add(vortex,"Share &Vortex mods",Content,389,Half,44);
        Add(review,"Re&view download",Content,389,Half,44);
        Add(local,"Use &my mods",Content+Half+18,389,Half,44);
        Add(share,"&Share extra mods",Content,443,Half,43);
        Add(files,"&Open mods folder",Content+Half+18,443,Half,43);
        Add(modsHint,"",Content,501,Wide,69);
        modsHint.ForeColor=Muted;
        vortex.Click+=delegate {if(vortex.Enabled && !busy) Change("vortex");};

        Add(setupInfo,"",Content,109,Wide,81);
        Add(refresh,"&Check for updates",Content,199,Half,45);
        refresh.AccessibleDescription="Install signed launcher updates, then check BZ MP and NetBird.";
        Add(shortcut,"Create &shortcut",Content+Half+18,199,Half,45);
        shortcut.AccessibleDescription="Create a desktop shortcut to check for updates and start the game through Steam.";
        Add(pathLabel,"",Content,282,Wide,77);
        pathLabel.AutoEllipsis=true;
        pathLabel.UseMnemonic=false;
        Add(browse,"Change game &folder",Content,366,Half,44);
        Add(rescan,"Rescan &Vortex",Content+Half+18,366,Half,44);
        Add(lower,"",Content,433,Wide,134);
        lower.ForeColor=Muted;
        browse.Click+=delegate {if(!busy && !Running())ChooseFolder();};
        rescan.Click+=delegate {if(!busy && !Running())RefreshSetup(false,false,false,true);};
        foreach(var b in new[]{useMine,share,local,files,refresh,shortcut,browse,rescan,goMods})ButtonStyle(b,false);
        foreach(var b in new[]{play,review,repair,vortex})ButtonStyle(b,true);
        foreach(var label in new[]{detail,network,profile,state,setupInfo,pathLabel,lower,modsHint,hint,modStatus})
            label.UseMnemonic=false;
        detail.AutoEllipsis=true;
        state.AutoEllipsis=true;
        play.AccessibleDescription="Start Below Zero through Steam or follow the setup instructions.";
        play.Font=new Font(Font.FontFamily,13,FontStyle.Bold);
        network.AccessibleDescription="NetBird service and launcher update status.";
        BuildTools();

        UpdatePage();
        ResumeLayout(true);
    }

    // Send players straight to the page that can resolve a blocked launch.
    bool ShowNextAction {get{return wasRunning ? !checkResume :
        ready && !starting && net==0 && (pending || VortexChanged);}}

    void UpdatePlay(bool home)
    {
        showPlay=home && ready && net==0 && !pending && !VortexChanged && !starting &&
            !wasRunning && play.Enabled && plan==null;
        bool notice=showPlay && !string.IsNullOrEmpty(detail.Text);
        float k=ClientSize.Width/(float)ClientW;
        detail.SetBounds((int)Math.Round((notice?Content:Content+19)*k),
            (int)Math.Round((notice?411:169)*k),(int)Math.Round((notice?Wide:Wide-38)*k),
            (int)Math.Round((notice?92:137)*k));
        detail.BackColor=notice?Ice:Color.White;
        detail.TextAlign=notice?ContentAlignment.TopLeft:ContentAlignment.MiddleLeft;
        play.SetBounds((int)Math.Round((showPlay?Content+29:Content+19)*k),
            (int)Math.Round((showPlay?279:323)*k),(int)Math.Round((showPlay?300:Half-38)*k),
            (int)Math.Round((showPlay?62:53)*k));
        files.Top=(int)Math.Round((home?323:443)*k);
        files.Height=(int)Math.Round((home?53:43)*k);
        files.Left=(int)Math.Round((home?Content+Half+37:Content+Half+18)*k);
        files.Width=(int)Math.Round((home?Half-38:Half)*k);
        playHelp.Visible=showPlay;
        bool shortcutNeeded=ShowNextAction;
        state.Visible=home;
        nextAction.Text=wasRunning?"Open host &settings":"&Review mods";
        nextAction.Visible=home && shortcutNeeded;
        play.Visible=home && !shortcutNeeded;
        detail.Visible=home && (!showPlay || notice);
        steamFriends.Visible=showPlay && !notice;
        bool guestPack=showPlay && RestoreBeforeHosting;
        useMine.Visible=guestPack;
        profile.Width=(int)Math.Round((guestPack?284:461)*k);
        hint.Width=(int)Math.Round((showPlay?421:Wide)*k);
        network.Visible=profile.Visible=home && ready && !wasRunning;
        repair.Visible=home && ready && net==12 && !wasRunning;
        goMods.Visible=home && ready && !wasRunning && !starting && !shortcutNeeded;
        goMods.Text=pending || VortexChanged?"Review mods":"Manage mods";
        goMods.AccessibleDescription="Review guest downloads and choose which mods to share when you host.";
        hint.Visible=home && !notice && !wasRunning && !shortcutNeeded && (!ready || net!=12);
        hint.Text=guestPack?"Your friend’s mods are active. Choose Use my mods to switch back and keep the download.":
            showPlay?"Right-click a friend in Steam and choose Join Game.":
            starting?"Watch for a Steam prompt to finish starting the game.":
            pending || VortexChanged?"Open Mods to check the files before playing.":
            !ready && files.Enabled?"Find the game folder in Steam by right-clicking Below Zero and choosing Manage > Browse local files.":
            ready && net==0?"In Below Zero, open Multiplayer to host or join.":
            ready && net==10?"Each player needs NetBird. BZ MP will connect you when the game starts.":
            ready?"After fixing NetBird, choose Check again to confirm your connection.":
            preparing?(queued?"Below Zero will start automatically when setup finishes.":"Choose Play when ready to start automatically after setup."):
            "Keep Below Zero closed until setup finishes. You can follow the progress in Console.";
        Invalidate();
    }

    void UpdatePage()
    {
        bool home=page==0, mods=page==1, setup=page==2;
        if(!mods)expanded=false;
        for(int i=0;i<tabs.Length;i++)
        {
            tabs[i].BackColor=i==page?Color.FromArgb(17,85,104):Rail;
            tabs[i].ForeColor=i==page?Color.White:Color.FromArgb(205,226,235);
            tabs[i].AccessibleDescription=i==page?"Selected page":"Ctrl+"+(i+1);
        }
        caption.Text=home?"MULTIPLAYER":mods?"MODS":setup?"SETUP":page==3?"SETTINGS":"CONSOLE";
        versionLabel.Text="Launcher "+Unified.Release+"\r\nBZ MP 3.0.5"+
            (profiles!=null && profiles.Length>7 && profiles[7]!=null && profiles[7].Length==64?
                "\r\nBuild "+profiles[7].Substring(0,8):"");
        files.Visible=(mods && !expanded && !pending) || (home && !ready && files.Enabled);
        UpdatePlay(home);
        heading.Visible=!home;
        heading.Text=mods?(pending?"Review your host's mods":VortexChanged?"Your Vortex files changed":"Your co-op mods"):
            setup?"Setup and updates":page==3?"Host settings":"Session activity";
        inventory.Visible=modStatus.Visible=expand.Visible=mods;
        modsHint.Visible=mods && !expanded;
        expand.Text=expanded?"Show &actions":"View full &list";
        inventory.Height=(int)Math.Round((expanded?376:pending?236:199)*ClientSize.Height/(double)ClientH);
        review.Top=local.Top=pending && !expanded?inventory.Bottom+(int)Math.Round(14*ClientSize.Height/(double)ClientH):vortex.Top;
        modStatus.Text=pending?(Unified.ReviewFailed?"Verification failed. Discard these files with Use my mods.":"Check the files before joining. Only trust plugins from a host you know."):
            !ready?"Open Play to finish setup.":profile.Text+"\r\n"+deployment[0];
        string list=pending?(profiles!=null && profiles.Length>5 ? profiles[5] : "Choose Review download to see the file list and SHA-256 hash."):
            !ready?"Open Play to finish setup.":string.IsNullOrEmpty(deployment[1])?
            "No Vortex mods found. After deploying mods, choose Setup > Rescan Vortex.":deployment[1];
        // Preserve the reader's scroll position when switching between views.
        list=list.Replace("\r\n","\n").Replace("\n","\r\n");
        if(inventory.Text!=list)inventory.Text=list;
        modsHint.Text=pending?"Use my mods discards the download and restores your own pack.":
            VortexChanged?"Check what changed with Update Vortex mods, or choose Use my mods to switch back.":
            selected && !VortexSelected?"You're using a host's pack. Select Use my mods before sharing your Vortex files.":
            sharing?"Guests can download this pack before joining. Original icons go to players after they join. Use a private session.":
            AutomaticPack?"Sharing is off. Choose Resume sharing to let guests download the pack again.":
            "Extra files stay local until you review them. After deploying in Vortex, use Setup > Rescan Vortex.";
        share.Visible=mods && !expanded && !pending;
        local.Visible=mods && !expanded;
        review.Visible=mods && !expanded && pending;
        vortex.Visible=mods && !expanded && !pending;
        vortex.Enabled=ready && refresh.Enabled && !pending && (!selected || VortexSelected) &&
            (deployment[2]=="ready" || deployment[2]=="changed" || deployment[2]=="active" && (!sharing || ReviewIcons));
        vortex.Text=deployment[2]=="changed"?"&Update Vortex mods":ReviewIcons && sharing?"&Review icons":
            deployment[2]=="active" && sharing?"Vortex mods shared":"Use &Vortex mods";
        setupInfo.Visible=pathLabel.Visible=lower.Visible=refresh.Visible=shortcut.Visible=browse.Visible=rescan.Visible=setup;
        setupInfo.Text=ready?network.Text+"\r\n"+profile.Text:state.Text;
        pathLabel.Text="Steam installation\r\n"+(Unified.Game??"Looking for Below Zero…");
        string update=wasRunning?"Close Below Zero before updating.":
            Changed?"Save or reload your host settings before updating.":
            Unified.StartupNotice()??"The launcher checks for updates when it opens.";
        string checkedAt=Unified.LastCheck==default(DateTime) || wasRunning || Changed ? "" :
            "  ·  Checked at "+Unified.LastCheck.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture);
        lower.Text=update+checkedAt+"\r\n\r\nThe update check also verifies BZ MP and NetBird. The desktop shortcut checks for updates before starting the game.";
        browse.Enabled=rescan.Enabled=ready && refresh.Enabled;
        ToolPage();
        if(home)AcceptButton=ShowNextAction?nextAction:play;
        else if(mods && !expanded && pending && review.Enabled)AcceptButton=review;
        else AcceptButton=null;
    }

    protected override bool ProcessCmdKey(ref Message msg,Keys keys)
    {
        int index=(int)(keys&Keys.KeyCode)-(int)Keys.D1;
        if((keys&Keys.Modifiers)==Keys.Control && index>=0 && index<tabs.Length)
        {
            page=index;
            UpdatePage();
            if(Visible)tabs[index].Focus();
            return true;
        }
        if(page==3 && keys==(Keys.Control|Keys.S)){if(apply.Enabled)apply.PerformClick();return true;}
        if(page==3 && keys==(Keys.Control|Keys.F)){findSetting.Focus();findSetting.SelectAll();return true;}
        if(page==1 && expanded && keys==Keys.Escape){expand.PerformClick();return true;}
        return base.ProcessCmdKey(ref msg,keys);
    }

    void DrawTab(Graphics g,Button tab,int index)
    {
        var before=g.Save();
        g.ScaleTransform(tab.Width/177f,tab.Height/45f);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(index==page)
        using(var selection=new SolidBrush(Aqua))g.FillRectangle(selection,0,0,4,45);
        using(var line=new Pen(index==page?Aqua:tab.ForeColor,1.8f))
        {
            line.LineJoin=LineJoin.Round;
            line.StartCap=line.EndCap=LineCap.Round;
            switch(index)
            {
                case 0:
                    g.DrawPolygon(line,new[]{new Point(19,15),new Point(19,30),new Point(31,22)});
                    break;
                case 1:
                    g.DrawPolygon(line,new[]{new Point(16,19),new Point(25,14),new Point(34,19),new Point(25,23)});
                    g.DrawLines(line,new[]{new Point(16,23),new Point(25,27),new Point(34,23)});
                    g.DrawLines(line,new[]{new Point(16,27),new Point(25,31),new Point(34,27)});
                    break;
                case 2:
                    g.DrawRectangle(line,16,15,18,12);
                    g.DrawLine(line,25,27,25,31);
                    g.DrawLine(line,20,31,30,31);
                    break;
                case 3:
                    for(int i=0;i<3;i++)
                    {
                        int y=16+i*7, x=i==1?29:21;
                        g.DrawLine(line,16,y,x-2,y);
                        g.DrawEllipse(line,x-2,y-2,4,4);
                        g.DrawLine(line,x+2,y,34,y);
                    }
                    break;
                default:
                    g.DrawLines(line,new[]{new Point(17,16),new Point(23,22),new Point(17,28)});
                    g.DrawLine(line,25,29,33,29);
                    break;
            }
        }
        g.Restore(before);
    }

    // Keep the landscape in the right half of the Play panel, clear of the controls.
    static void DrawIceShelf(Graphics g)
    {
        var before=g.Save();
        g.TranslateTransform(Content+338,152);
        g.SetClip(new Rectangle(0,0,309,245));
        using(var sky=new LinearGradientBrush(new Point(0,0),new Point(0,158),Color.FromArgb(153,219,235),Color.FromArgb(236,251,252)))
            g.FillRectangle(sky,0,0,309,156);
        g.FillEllipse(Brushes.White,113,42,61,61);
        using(var far=new SolidBrush(Color.FromArgb(151,205,222)))
            g.FillPolygon(far,new[]{new Point(0,148),new Point(74,105),new Point(86,109),new Point(126,79),
                new Point(192,121),new Point(258,85),new Point(309,98),new Point(309,157),new Point(0,157)});
        using(var cliff=new SolidBrush(Color.FromArgb(52,137,166)))
            g.FillPolygon(cliff,new[]{new Point(72,157),new Point(160,105),new Point(189,103),new Point(236,52),
                new Point(250,59),new Point(280,27),new Point(309,41),new Point(309,157)});
        g.FillPolygon(Brushes.White,new[]{new Point(160,105),new Point(189,103),new Point(236,52),new Point(250,59),
            new Point(280,27),new Point(309,41),new Point(309,64),new Point(276,46),new Point(251,92),
            new Point(231,71),new Point(220,108),new Point(188,119)});
        using(var sea=new LinearGradientBrush(new Point(0,148),new Point(0,246),Color.FromArgb(90,197,208),Teal))
            g.FillRectangle(sea,0,148,309,98);
        using(var reflection=new Pen(Color.FromArgb(135,Color.White),2f))
        {
            g.DrawLine(reflection,70,152,196,152);
            g.DrawLine(reflection,99,159,171,159);
            g.DrawLine(reflection,156,170,208,170);
            g.DrawLine(reflection,122,176,153,176);
        }
        using(var shelf=new SolidBrush(Rail))
            g.FillPolygon(shelf,new[]{new Point(309,130),new Point(241,147),new Point(210,172),new Point(279,197),
                new Point(261,214),new Point(147,245),new Point(309,245)});
        g.FillPolygon(Brushes.White,new[]{new Point(309,130),new Point(241,147),new Point(210,172),new Point(309,152)});
        using(var fog=new LinearGradientBrush(new Point(0,0),new Point(106,0),Color.White,Color.Transparent))
            g.FillRectangle(fog,0,0,106,245);
        g.Restore(before);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        var g=e.Graphics;
        var save=g.Save();
        g.ScaleTransform(ClientSize.Width/(float)ClientW,ClientSize.Height/(float)ClientH);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var railBrush=new SolidBrush(Rail))g.FillRectangle(railBrush,0,0,201,ClientH);
        using(var line=new Pen(Aqua,2.4f))
        {
            line.LineJoin=LineJoin.Round;
            g.DrawEllipse(line,23,26,34,34);
            g.DrawBezier(line,22,44,31,33,46,54,58,40);
            g.DrawLine(line,40,20,40,31);
        }
        using(var edge=new Pen(IceEdge))
        {
            if(page==0)
            {
                g.FillRectangle(Brushes.White,Content,151,Wide,247);
                if(showPlay)DrawIceShelf(g);
                g.DrawRectangle(edge,Content,151,Wide,247);
                using(var stripe=new SolidBrush(Teal))g.FillRectangle(stripe,Content,151,4,247);
            }
            if(page==0 && ready && !wasRunning)g.DrawLine(edge,Content,509,Content+Wide,509);
            if(page==2)g.DrawLine(edge,Content,265,Content+Wide,265);
        }
        g.SetClip(new RectangleF(0,414,201,81));
        for(int i=0;i<13;i++)
        using(var line=new Pen(Color.FromArgb(28,85+3*i,109+2*i),1.25f))
            g.DrawBezier(line,-10,437+i*4,78,461-i*2,147,405+i*4,219,434+i*4);
        g.Restore(save);
    }
}
