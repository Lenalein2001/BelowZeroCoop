using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class CoopWindow
{
    readonly ComboBox categories=new ComboBox();
    readonly TextBox findSetting=new TextBox(), activity=new TextBox();
    readonly Panel editor=new Panel();
    readonly Button apply=new Button(), reload=new Button(), resetGroup=new Button(), clearLog=new Button(), copyLog=new Button();
    readonly Label editing=new Label(), searchLabel=new Label(), consoleHint=new Label(), groupLabel=new Label();
    readonly List<string> logLines=new List<string>();
    readonly List<RuleRow> settings=new List<RuleRow>();
    string stamp, access="", previousStatus="";
    bool filling;
    DateTime nextRoleCheck;
    sealed class RuleRow
    {
        internal string Key,Group,Label,Description;
        internal int Minimum,Maximum,Step,Saved,Value,Default;
    }

    bool Changed {get{return settings.Any(r=>r.Value!=r.Saved);}}
    bool CanSave {get{return stamp!=null && (access=="local" || access=="hosting") && !busy && !starting;}}

    Font helpFont;
    void BuildTools()
    {
        Add(groupLabel,"Group",Content,119,61,31);
        Add(categories,"",Content+65,116,253,34);
        categories.DropDownStyle=ComboBoxStyle.DropDownList;
        categories.DrawMode=DrawMode.OwnerDrawFixed;
        categories.ItemHeight=categories.Font.Height+4;
        categories.DrawItem+=delegate(object sender,DrawItemEventArgs e)
        {
            e.DrawBackground();
            int current=e.Index>=0?e.Index:categories.SelectedIndex;
            if(current>=0 && current<categories.Items.Count)
                TextRenderer.DrawText(e.Graphics,(string)categories.Items[current],categories.Font,e.Bounds,
                    categories.Enabled?e.ForeColor:SystemColors.GrayText,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        };
        categories.AccessibleName="Settings category";
        categories.SelectedIndexChanged+=delegate{if(!filling)BuildRows();};
        Add(searchLabel,"&Find",Content+340,119,47,31);
        Add(findSetting,"",Content+393,116,255,31);
        findSetting.AccessibleName="Search all settings";
        findSetting.TextChanged+=delegate{if(!filling) BuildRows();};
        Add(editor,"",Content,164,Wide,273);
        editor.AutoScroll=true;
        editor.BackColor=Color.White;
        helpFont=new Font(editor.Font.FontFamily,10f);
        Disposed+=delegate{helpFont.Dispose();};
        editor.AccessibleName="Host rules";
        Add(editing,"",Content,450,Wide,52);
        findSetting.AccessibleDescription="Search across all groups. Press Escape to return to the selected group.";
        findSetting.KeyDown+=delegate(object sender,KeyEventArgs e)
        {
            if(e.KeyCode==Keys.Escape && findSetting.TextLength>0){findSetting.Clear();e.SuppressKeyPress=true;}
        };
        editor.AccessibleDescription="Use Tab to move through rules and Space to switch a setting on or off.";
        editing.ForeColor=Muted;
        Add(apply,"&Save changes",Content,514,223,45);
        Add(reload,"&Reload",Content+238,514,152,45);
        Add(resetGroup,"Reset &shown settings",Content+405,514,243,45);
        ButtonStyle(apply,true);
        ButtonStyle(reload,false);
        ButtonStyle(resetGroup,false);
        apply.Click+=delegate{SaveRules();};
        reload.Click+=delegate{
            if(!Changed || MessageBox.Show(this,"Discard your unsaved changes and reload settings?",Text,
               MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK)LoadRules(null);
        };
        resetGroup.Click+=delegate{
            foreach(var r in VisibleRules())r.Value=r.Default;
            BuildRows();
        };
        Add(activity,"",Content,117,Wide,320);
        activity.Multiline=true;
        activity.ScrollBars=ScrollBars.Vertical;
        activity.ReadOnly=true;
        activity.Font=new Font("Consolas",11);
        activity.ForeColor=Color.FromArgb(200,241,239);
        activity.BackColor=Rail;
        activity.BorderStyle=BorderStyle.FixedSingle;
        activity.AccessibleName="Launcher activity";
        Add(consoleHint,"Copy the log before closing the launcher. It only covers this session.",Content,450,Wide,53);
        consoleHint.ForeColor=Muted;
        Add(copyLog,"Copy &log",Content,514,215,45);
        Add(clearLog,"&Clear",Content+230,514,165,45);
        ButtonStyle(copyLog,true);
        ButtonStyle(clearLog,false);
        copyLog.Click+=delegate{
            try{if(activity.TextLength>0)Clipboard.SetText(activity.Text);}
            catch(Exception){Error("Couldn't copy the log. Select the text and press Ctrl+C.");}
        };
        clearLog.Click+=delegate {logLines.Clear();activity.Clear();copyLog.Enabled=false;};
        Record("Below Zero Co-op "+Unified.Release+" started.");
    }

    // Only application-owned messages enter the console. Never echo command
    // lines, usernames, lobby codes, server addresses or raw exception text.
    void Record(string message)
    {
        if(logLines.Count>=120)logLines.RemoveAt(0);
        logLines.Add(DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture)+"  "+message);
        activity.Lines=logLines.ToArray();
        activity.SelectionStart=activity.TextLength;
        activity.ScrollToCaret();
        copyLog.Enabled=true;
    }

    void RecordSetup(string message)
    {
        switch(message)
        {
            case "Checking for launcher updates…": case "Checking for BZ MP updates…":
            case "Checking Below Zero and BZ MP…": case "Verifying the launcher update…":
            case "Checking the Tech Pistol model and icon…": case "Checking BepInEx, Nautilus and Map…":
            case "Preparing Steam joins…": Record(message); break;
            default:
                if(message==null)return;
                if(message.StartsWith("Downloading Below Zero Co-op ",StringComparison.Ordinal))
                    Record("Downloading a launcher update.");
                if(message.StartsWith("Installing BZ MP ",StringComparison.Ordinal))
                    Record("Installing BZ MP files.");
                break;
        }
    }

    void RecordStatus()
    {
        string text=network.Text+"  ·  "+profile.Text;
        if(pending)text+="  Download ready for review.";
        if(VortexChanged)text+="  Vortex deployment changed.";
        if(text!=previousStatus)
        {
            Record(text);
            if(deployment.Length>0)Record(deployment[0]);
            previousStatus=text;
        }
    }

    void ToolPage()
    {
        bool prefs=page==3, log=page==4;
        groupLabel.Visible=categories.Visible=searchLabel.Visible=findSetting.Visible=editor.Visible=editing.Visible=
            apply.Visible=reload.Visible=resetGroup.Visible=prefs;
        activity.Visible=consoleHint.Visible=copyLog.Visible=clearLog.Visible=log;
        if(prefs)
        {
            if(stamp==null && !busy)LoadRules(null);
            else RuleStatus();
        }
        if(log){activity.SelectionStart=activity.TextLength;activity.ScrollToCaret();}
    }

    void PollRole()
    {
        if(DateTime.UtcNow<nextRoleCheck || busy || (page!=3 && page!=4))return;
        nextRoleCheck=DateTime.UtcNow.AddSeconds(2);
        try
        {
            string mode=Unified.SettingsAccess();
            if(mode!=access)
            {
                access=mode;
                Record(mode=="hosting"?"Hosting. Live settings are available.":mode=="locked"?
                    "Game running. Host settings are read-only here.":"Game closed. Local settings are available.");
                if(page==3 && !Changed){LoadRules(null);return;}
                if(page==3)RuleStatus();
            }
            if(page==3 && stamp!=null)
            {
                if(!Changed && mode!="locked" && Unified.SettingsRevision()!=stamp)
                {
                    LoadRules(null);
                    if(stamp!=null)Record("Refreshed settings changed outside the launcher.");
                }
                else RuleStatus(false);
            }
        }
        catch(Exception)
        {
            access="locked";
            if(page==3){RuleStatus(false);editing.Text="Couldn't check host settings. Select Reload to try again.";}
        }
    }

    IEnumerable<RuleRow> VisibleRules()
    {
        string search=findSetting.Text.Trim();
        return settings.Where(r=>search.Length==0?r.Group==(string)categories.SelectedItem:
           (r.Group+" "+r.Label+" "+r.Key+" "+r.Description).IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0);
    }

    void RuleStatus(bool message=true)
    {
        apply.Enabled=CanSave && Changed;
        reload.Enabled=!busy && !starting;
        editor.Enabled=CanSave;
        resetGroup.Enabled=CanSave && VisibleRules().Any();
        categories.Enabled=findSetting.Text.Trim().Length==0 && stamp!=null;
        apply.Text=Changed?"&Save changes ("+settings.Count(r=>r.Value!=r.Saved)+")":"&Save changes";
        if(message) editing.Text=busy?"Waiting for setup to finish…":access=="locked"?
            "Only the host can edit these settings while playing.":Changed?
            "Save changes to apply all your edits, including those outside this view.":access=="hosting"?
            "You're hosting. Saved changes sync to everyone in the session.":
            "When you host, guests use your rules. Save changes to sync them while playing.";
    }

    void LoadRules(string[] rows)
    {
        filling=true;
        try
        {
            rows=rows??Unified.HostSettings();
            string selectedGroup=categories.SelectedItem as string;
            settings.Clear();
            categories.Items.Clear();
            stamp=rows[0];access=rows[1];
            foreach(string item in rows.Skip(2))
            {
                string[] p=item.Split('|');
                if(p.Length!=9 || String.IsNullOrWhiteSpace(p[8]))throw new FormatException();
                var row=new RuleRow{Key=p[0],Group=p[1],Label=p[2],Description=p[8],Minimum=Int32.Parse(p[3]),Maximum=Int32.Parse(p[4]),
                    Step=Int32.Parse(p[5]),Saved=Int32.Parse(p[6]),Value=Int32.Parse(p[6]),Default=Int32.Parse(p[7])};
                settings.Add(row);
                if(!categories.Items.Contains(row.Group))categories.Items.Add(row.Group);
            }
            categories.SelectedIndex=selectedGroup==null?0:Math.Max(0,categories.Items.IndexOf(selectedGroup));
            BuildRows();
        }
        catch(Exception ex)
        {
            stamp=null;access="locked";RuleStatus(false);
            editing.Text=ex is System.IO.IOException && ex.Message.Length<116 ? ex.Message :
                "Couldn't read the settings. Check Coop.cfg and select Reload.";
            Record("Couldn't read the local host settings.");
        }
        finally{filling=false;}
    }

    void SaveRules()
    {
        if(!CanSave || !Changed)return;
        try
        {
            string[] changes=settings.Where(r=>r.Saved!=r.Value).Select(r=>r.Key+"="+r.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
            LoadRules(Unified.SaveSettings(stamp,changes));
            if(stamp==null)return;
            editing.Text=access=="hosting"?"Saved. The host will sync these changes to everyone.":"Saved for your next hosted session.";
            Record("Saved "+changes.Length+" host setting"+(changes.Length==1?".":"s."));
        }
        catch(Exception ex)
        {
            editing.Text=ex is System.IO.IOException && ex.Message.Length<116?ex.Message:"Couldn't save your changes. Reload and try again.";
            Record("Settings were not saved. Check Settings for details.");
        }
    }

    void BuildRows()
    {
        editor.SuspendLayout();
        try
        {
            editor.AutoScrollPosition=Point.Empty;
            while(editor.Controls.Count!=0)editor.Controls[0].Dispose();
            float k=editor.Width/(float)Wide;
            int y=0;
            foreach(var item in VisibleRules())
            {
                RuleRow rule=item;
                var label=new Label{Text=rule.Label,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
                label.SetBounds((int)(14*k),y+(int)(4*k),(int)(464*k),(int)(33*k));
                editor.Controls.Add(label);
                int width=(int)(464*k);
                var help=new Label{Text=rule.Description,UseMnemonic=false,ForeColor=Muted,Font=helpFont,Tag="help"};
                int lines=TextRenderer.MeasureText(help.Text,help.Font,new Size(width,800),TextFormatFlags.WordBreak).Height;
                help.SetBounds((int)(14*k),label.Bottom,width,lines+(int)(3*k));
                editor.Controls.Add(help);
                if(rule.Maximum==1)
                {
                    var toggle=new CheckBox{Checked=rule.Value!=0,AccessibleName=rule.Label,AccessibleDescription=rule.Description,Text=rule.Value==1?"On":"Off"};
                    toggle.SetBounds((int)(517*k),y,(int)(90*k),(int)(47*k));
                    toggle.CheckedChanged+=delegate{rule.Value=toggle.Checked?1:0;toggle.Text=toggle.Checked?"On":"Off";RuleStatus();};
                    editor.Controls.Add(toggle);
                }
                else
                {
                    var field=new NumericUpDown{Minimum=rule.Minimum,Maximum=rule.Maximum,Increment=rule.Step,
                       Value=rule.Value,AccessibleName=rule.Label,AccessibleDescription=rule.Description,TextAlign=HorizontalAlignment.Right};
                    field.SetBounds((int)(506*k),y+(int)(10*k),(int)(101*k),(int)(30*k));
                    field.ValueChanged+=delegate{
                        int v=(int)field.Value;
                        rule.Value=Math.Min(rule.Maximum,rule.Minimum+(int)Math.Round((v-rule.Minimum)/(double)rule.Step,MidpointRounding.AwayFromZero)*rule.Step);
                        if(field.Value!=rule.Value)field.Value=rule.Value;
                        RuleStatus();
                    };
                    editor.Controls.Add(field);
                    var range=new Label{Text=rule.Minimum+" – "+rule.Maximum,Font=helpFont,ForeColor=Muted,
                        Tag="range",TextAlign=ContentAlignment.TopRight};
                    range.SetBounds((int)(485*k),field.Bottom+(int)(3*k),(int)(122*k),(int)(24*k));
                    editor.Controls.Add(range);
                }
                y=Math.Max(y+(int)(74*k),help.Bottom+(int)(11*k));
            }
            if(y==0)editor.Controls.Add(new Label{Text="No matching settings.",Left=14,Top=15,AutoSize=true});
            RuleStatus();
        }
        finally{editor.ResumeLayout(true);}
    }
}
