using System.Windows;
using System.Windows.Controls.Primitives;
using Wpf=System.Windows.Controls;

namespace TerminalLink;
public partial class DesktopWindow {
 CodexPanel codexPanel=new("","",null,null,[]);
 Wpf.ContextMenu? codexMenu;
 // Control data only. This marker is never assigned to a tab, sent, or treated as conversation evidence.
 static readonly Conversation startPanelContext=new("",[],false,source:"start");
 internal Conversation? DemoStartContext;
 static Conversation? PanelContext(DesktopTab? tab)=>tab is {Original:null,NewIdentity.Length:>0}?startPanelContext:tab?.Original;
 CodexPanel PanelFor(DesktopTab? tab){
  var context=PanelContext(tab);
  if(demo&&ReferenceEquals(context,startPanelContext)&&DemoStartContext!=null)context=DemoStartContext;
  return CodexControls.For(context,tab?.Frame,tab?.Settings,tab?.Original?.id??tab?.NewIdentity);
 }
 // Pending labels are presentation only. Eligibility and command parameters still
 // come from the verified panel, never from an optimistic selection.
 sealed record PreviewSetting(DesktopTab Tab,long Version,string Thread,string Identity,string Model,string Effort);
 PreviewSetting? pendingSetting;
 PreviewSetting? PendingSetting(){
  var p=pendingSetting;
  return p!=null&&selectionVersion==p.Version&&CurrentPanelTarget()==(p.Tab,p.Thread,p.Identity)?p:null;
 }
 (DesktopTab? tab,string thread,string identity) panelTarget;
 (DesktopTab? tab,string thread,string identity) CurrentPanelTarget()=>(selected,selected?.Original?.id??"",selected?.NewIdentity??"");
 internal Func<string,Task<CodexSetting?>>? DemoCommand;
 internal Func<bool>? DemoConfirmCompact;
 void InitializeCodexControls(){
  foreach(var button in new[]{ModelButton,EffortButton,UsageButton,CommandButton}){
   button.Click+=(_,_)=>{
    if(selected is not {} tab)return;
    DismissCodexMenu();UpdateCodexControls();
    var menu=BuildCodexMenu(button,tab,codexPanel);
    menu.Closed+=(_,_)=>{if(codexMenu==menu)codexMenu=null;};
    codexMenu=menu;menu.IsOpen=true;
   };
  }
 }
 void DismissCodexMenu(){if(codexMenu is {} menu)menu.IsOpen=false;codexMenu=null;}
 static string EffortLabel(string level)=>level switch{
  "none"=>"없음","minimal"=>"최소","low"=>"낮음","medium"=>"중간","high"=>"높음","xhigh"=>"매우 높음",
  "ultra"=>"울트라","max"=>"최대","persistent"=>"지속",_=>"추론"
 };
 bool ModelsChanged(CodexPanel next){
  if(next.model!=codexPanel.model||next.effort!=codexPanel.effort)return true;
  var old=codexPanel.models;
  return !ReferenceEquals(next.models,old)&&(next.models.Length!=old.Length||
   next.models.Where((model,index)=>model.slug!=old[index].slug||!model.efforts.SequenceEqual(old[index].efforts)).Any());
 }
 bool CodexChanged(CodexPanel panel)=>CurrentPanelTarget()!=panelTarget||ModelsChanged(panel)||
  panel.weekly!=codexPanel.weekly||panel.primary!=codexPanel.primary;
 void UpdateCodexControls(){
  var panel=PanelFor(selected);
  var target=CurrentPanelTarget();
  if(codexMenu is {} menu){
   if(target!=panelTarget||((menu.PlacementTarget==ModelButton||menu.PlacementTarget==EffortButton)&&ModelsChanged(panel)))DismissCodexMenu();
   else if(menu.PlacementTarget==UsageButton&&(panel.weekly!=codexPanel.weekly||panel.primary!=codexPanel.primary)){
    // A quota sample must not dismiss an open picker or expire a visible reset time.
    var labels=menu.Items.OfType<Wpf.MenuItem>().Take(2).Select(i=>(Wpf.TextBlock)i.Header).ToArray();
    labels[0].Text=UsageText("주간",panel.weekly);labels[1].Text=UsageText("단기",panel.primary);
   }
  }
  panelTarget=target;
  codexPanel=panel;
  WeeklyUsage.Text=panel.weekly is {} week?$"{week.usedPercent:0}%":"--%";
  UsageButton.ToolTip="Codex 사용률과 초기화 시각 보기";
  if(PendingSetting() is {} p)panel=panel with{model=p.Model,effort=p.Effort};
  ModelText.Text=panel.model.Length==0?"모델":panel.model;
  ModelButton.ToolTip=panel.model.Length>0?"모델 선택 · "+panel.model:"모델 선택";
  EffortText.Text=panel.effort.Length==0&&PendingSetting()!=null?"자동":EffortLabel(panel.effort);
  EffortButton.ToolTip=panel.effort.Length>0?"추론 수준 · "+panel.effort:"추론 수준 선택";
  UsageButton.IsEnabled=selected!=null;
  ModelButton.IsEnabled=EffortButton.IsEnabled=CommandButton.IsEnabled=!busy&&selected is {CanClose:true};
 }
 static string UsageText(string period,WeeklyUsage? usage){
  if(usage==null)return period+" 사용률 · 확인된 정보가 없습니다.";
  static string Local(long time)=>DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime().ToString("MM월 dd일 HH:mm");
  return $"{period} 사용률  {usage.usedPercent:0.#}%   ·   잔여 {100-usage.usedPercent:0.#}%\n초기화  {Local(usage.resetsAt)}\n확인  {Local(usage.observedAt)}";
 }
 Wpf.ContextMenu BuildCodexMenu(Wpf.Button anchor,DesktopTab tab,CodexPanel panel){
  var menu=new Wpf.ContextMenu{
   Style=(Style)Resources["CommandMenu"],PlacementTarget=anchor,Placement=anchor==UsageButton?PlacementMode.Bottom:PlacementMode.Top,
   VerticalOffset=anchor==UsageButton?6:-6,MinWidth=210,MaxWidth=400,MaxHeight=380
  };
  string thread=tab.Original?.id??"",identity=tab.NewIdentity;long version=selectionVersion;
  void Add(string label,string? command=null,bool current=false){
   var item=new Wpf.MenuItem{Header=new Wpf.TextBlock{Text=label,TextWrapping=TextWrapping.Wrap},Tag=command,Style=(Style)Resources["CommandOption"],IsEnabled=command!=null&&!busy&&tab.CanClose};
   if(current)item.Foreground=ThemedWindow.Brush("#89E2D5");
   if(command!=null)item.Click+=async(_,_)=>await RunCommand(tab,thread,command,identity,version);
   menu.Items.Add(item);
  }
  if(anchor==UsageButton){
   Add(UsageText("주간",panel.weekly));Add(UsageText("단기",panel.primary));
   Add("터미널에서 상태 확인    /status","/status");
  }else if(anchor==ModelButton){
   Add(panel.models.Length>0?"모델 선택":"확인된 모델 목록이 없습니다.");
   foreach(var model in panel.models){
    bool current=panel.model==model.slug;
    string keep=model.efforts.Contains(panel.effort)?" --reasoning="+panel.effort:"";
    Add((current?"✓  ":"")+model.slug,"/model "+model.slug+keep,current);
   }
   Add("터미널에서 모델 선택    /model","/model");
  }else if(anchor==EffortButton){
   var efforts=panel.models.FirstOrDefault(m=>m.slug==panel.model)?.efforts??[];
   Add(efforts.Length>0?"추론 수준 선택":"현재 모델의 추론 수준을 확인할 수 없습니다.");
   foreach(string effort in efforts){
    bool current=panel.effort==effort;
    Add((current?"✓  ":"")+EffortLabel(effort)+"    "+effort,"/model --reasoning="+effort,current);
   }
   Add("터미널에서 모델 선택    /model","/model");
  }else{
   Add("터미널에서 실행");
   Add("사용 현황    /status","/status");Add("변경 내용    /diff","/diff");Add("단축키 도움말    ?","/help");
   Add("이전 대화 열기    /resume","/resume");Add("대화 압축…    /compact","/compact");
  }
  return menu;
 }
 async Task RunCommand(DesktopTab tab,string thread,string command,string identity="",long? version=null){
  long menuVersion=version??selectionVersion;
  bool SameTarget()=>!closing&&selected==tab&&tab.CanClose&&!phoneView&&menuVersion==selectionVersion&&
   (tab.Original?.id??"")==thread&&tab.NewIdentity==identity;
  bool Current()=>!busy&&SameTarget();
  if(!Current())return;
  if(command=="/compact"){
   bool confirmed=demo?DemoConfirmCompact?.Invoke()==true:MessageDialog.Confirm(this,"대화 압축","Codex가 현재 대화의 이전 내용을 요약합니다. 계속할까요?","압축");
   if(!confirmed||!Current())return;
  }
  var baseline=PanelFor(tab);
  try{CodexControls.CheckPanel(baseline,command);}
  catch(IOException e){Error(e.Message);return;}
  bool direct=command.StartsWith("/model ",StringComparison.Ordinal);
  var target=tab.Target;var view=tab.View(false);
  var before=tab.Original;
  actionError="";busy=true;
  if(direct){
   var args=command[7..].Split(' ');
   string model=args[0].StartsWith("--",StringComparison.Ordinal)?baseline.model:args[0];
   string effort=args[^1].StartsWith("--reasoning=",StringComparison.Ordinal)?args[^1][12..]:"";
   pendingSetting=new(tab,menuVersion,thread,identity,model,effort);
   view.CommandUntil=0;
  }
  if(!direct&&!terminalView)SetView(true);
  RenderState();
  try{
   CodexSetting? applied;
   if(demo)applied=DemoCommand!=null?await DemoCommand(command):null;
   else applied=await Task.Run(()=>session.Command(target,thread,identity,command,life.Token,()=>Dispatcher.InvokeAsync(()=>{
    if(!SameTarget())throw new IOException("명령을 보내기 전에 대화가 바뀌었습니다.");
    CodexControls.CheckPanel(PanelFor(tab),command);
   },System.Windows.Threading.DispatcherPriority.Normal,life.Token).Task));
   if(direct&&SameTarget()&&tab.View(false)==view){
    if(applied==null)throw new IOException("변경된 설정을 확인하지 못했습니다. 터미널에서 확인하세요.");
    tab.Settings.Confirm(before?.id??identity,before,applied);
    view.CommandStatus="이 대화에 설정을 적용했습니다.";
    view.CommandUntil=Environment.TickCount64+7000;
   }
  }catch(Exception e){
   if(SameTarget()&&tab.View(false)==view)Error(e is TimeoutException?"명령 전달 여부를 터미널에서 확인하세요. 자동으로 다시 보내지 않습니다.":e.Message);
  }finally{pendingSetting=null;busy=false;if(!closing){RenderState();WakeRead();}}
 }
}
