using System.Text.Json;
namespace TerminalLink;
internal static class AttachmentTransferChecks {
 internal static void Run(Action<bool,string> check){
  ColdPreparation(check);
  AttachmentTarget(check);
  string hash=new('A',64),dir="/tmp/terminallink-attachments-v2-1000/"+new string('a',32);
  var mixed=new RemoteImages.Upload(null!,dir,[new("0.png",12,hash),new("1.file.pdf",19,hash,false,"보고서.pdf")]);
  RemoteImages.Validate(mixed);
  var pasted=new List<string>();int entered=0,verified=0;var drafts=new List<(int,string)>();
  RemoteImages.Deliver(mixed,"확인해 줘",()=>verified++,(n,t)=>drafts.Add((n,t)),pasted.Add,()=>entered++);
  check(entered==1&&pasted.Count==2&&pasted[0]==dir+"/0.png"&&pasted[1].Contains("- 보고서.pdf: \""+dir+"/1.file.pdf\"")&&pasted[1].Contains("원격 저장 경로"),"mixed SSH upload attaches image and references the remote document once");
  check(drafts[^1]==(1,pasted[1])&&verified>=3,"mixed attachment verifies complete native draft before Enter");
  var fileOnly=new RemoteImages.Upload(null!,dir,[new("0.file.txt",0,hash,false,"empty.txt")]);
  pasted.Clear();entered=0;
  RemoteImages.Deliver(fileOnly,"",()=>{},(n,t)=>{if(n!=0)throw new Exception("document became image");},pasted.Add,()=>entered++);
  check(entered==1&&pasted.Count==1&&pasted[0].Contains("첨부한 파일을 확인해 줘.")&&fileOnly.ImagePaths.Length==0,"file-only and empty file submit as a document rather than a photo");
  bool Reject(Action action){try{action();return false;}catch(IOException){return true;}}
  check(Reject(()=>RemoteImages.Validate(mixed with{photos=[new("../secret",1,hash,false,"x.pdf")]})),"remote path traversal is rejected");
  check(Reject(()=>RemoteImages.Validate(fileOnly with{photos=[new("0.file.pdf",FileUploads.MaxBytes+1L,hash,false,"x.pdf")]})),"oversize remote file is rejected before upload");
  check(Reject(()=>RemoteImages.Validate(fileOnly with{photos=[new("0.file.txt",1,hash,false,"bad\nname.txt")]})),"file display name cannot add a prompt line");
  check(Reject(()=>RemoteImages.Validate(fileOnly with{directory="/tmp/outside/"+new string('a',32)})),"remote reference remains inside private attachment storage");
  entered=0;int attempts=0;
  check(Reject(()=>RemoteImages.Deliver(mixed,"caption",()=>{if(++attempts==2)throw new IOException("changed identity");},(_,_)=>{},_=>{},()=>entered++))&&entered==0,"identity change during attachment never presses Enter");
  var old=JsonSerializer.Deserialize<RemoteImages.Photo>("{\"name\":\"0.png\",\"size\":1,\"sha256\":\""+hash+"\"}")!;
  check(old.image&&old.title=="","legacy image metadata still deserializes as an image");
  check(ImageInput.FilePrompt("caption",[new("C:\\fixture\\x.pdf","x.pdf")]).StartsWith("caption\n\n첨부 파일 (PC 저장 경로):\n"),"existing local file prompt is unchanged");
  var document=new FileUploads.Attachment("C:\\fixture\\report.pdf","report.pdf");
  string fullCaption=new('x',ConsoleNative.InputTextLimit);
  foreach(bool remote in new[]{false,true}){
   int writes=0,submits=0;bool invalid=Reject(()=>{
    if(remote)RemoteImages.Deliver(mixed,fullCaption,()=>{},(_,_)=>{},_=>writes++,()=>submits++);
    else ImageInput.Deliver(["C:\\fixture\\photo.png"],ImageInput.FilePrompt(fullCaption,[document]),()=>{},(_,_)=>{},_=>writes++,()=>submits++);
   });
   check(invalid&&writes==0&&submits==0,$"{(remote?"SSH":"Local")} assembled text over its input limit is rejected before any image or caption is injected");
  }
  string exact=ImageInput.FilePrompt(new string('x',ConsoleNative.InputTextLimit-ImageInput.FilePrompt("x",[document]).Length+1),[document]);
  var fullDraft=new List<string>();int fullEnters=0;
  ImageInput.Deliver(["C:\\fixture\\photo.png"],exact,()=>{},(_,_)=>{},fullDraft.Add,()=>fullEnters++);
  check(exact.Length==ConsoleNative.InputTextLimit&&fullDraft.Count==2&&fullDraft[1]==exact&&fullEnters==1,"The complete attachment request at the native input limit submits once");
  int invalidPathWrites=0;
  check(Reject(()=>ImageInput.Deliver(["C:\\fixture\\photo.png",new string('x',ConsoleNative.InputTextLimit+1)],"caption",()=>{},(_,_)=>{},_=>invalidPathWrites++,()=>invalidPathWrites++))&&invalidPathWrites==0,
   "An invalid later image path cannot leave an earlier image in the terminal composer");
  foreach(bool remote in new[]{false,true}){
   int images=0,submits=0;string caption="";var output=new List<string>();
   var four=new[]{"0.png","1.png","2.png","3.png"};
   ConsoleFrame FourFrame(){string text="› "+string.Concat(Enumerable.Range(1,images).Select(i=>"[Image #"+i+"] "))+caption;return new("fixture",text,188,62,text.Length,0,[]);}
   void VerifyDraft(int n,string t)=>ImageInput.WaitDraft(FourFrame,n,t,()=>{},()=>{});
   void PasteFour(string value){output.Add(value);if(value.EndsWith(".png",StringComparison.Ordinal))images++;else caption=value;}
   if(remote){var upload=new RemoteImages.Upload(null!,dir,four.Select(n=>new RemoteImages.Photo(n,12,hash)).ToArray());RemoteImages.Validate(upload);RemoteImages.Deliver(upload,"네 장 확인",()=>{},VerifyDraft,PasteFour,()=>submits++);}
   else ImageInput.Deliver(four,"네 장 확인",()=>{},VerifyDraft,PasteFour,()=>submits++);
   check(images==4&&submits==1&&output.Count==5&&output[^1]=="네 장 확인",$"Four {(remote?"SSH":"local")} photos pass actual draft matching and submit once");
  }
  check(RemoteImages.FileName(0,"자료.PDF")=="0.file.pdf"&&RemoteImages.FileName(1,"strange.$(cmd)")=="1.file","remote storage names are generated and preserve safe file extensions");
  // Run the actual local/SSH delivery, wait and draft parsers together. Previous
  // tests replaced draft validation with an accepting stub and missed U+00BB.
  foreach(string prefix in new[]{"›","»"})foreach(bool remote in new[]{false,true}){
   string native="";int imageCount=0,enterCount=0,reads=0,lag=1;var writes=new List<string>();
   ConsoleFrame Frame(){reads++;if(lag-->0)return new("fixture","\n\n? for shortcuts",188,62,2,58,[]);
    string value=string.Join("",Enumerable.Repeat("[Image #1] ",imageCount))+native;
    string rendered=prefix+" "+(value.Length==0?"Ask Codex to do anything":value);
    string[] lines=rendered.Split('\n');
    return new("fixture",rendered,188,62,value.Length==0?2:lines[^1].Length,lines.Length-1,[]);
   }
   void Draft(int n,string t)=>ImageInput.WaitDraft(Frame,n,t,()=>{},()=>{});
   void Paste(string value){writes.Add(value);if(value.EndsWith("0.png",StringComparison.Ordinal))imageCount++;else native=value;lag=1;}
   for(int pass=0;pass<2;pass++){
    native="";imageCount=0;
    if(remote)RemoteImages.Deliver(mixed,"첨부 확인 👋",()=>{},Draft,Paste,()=>enterCount++);
    else ImageInput.Deliver(["C:\\fixture\\0.png"],ImageInput.FilePrompt("첨부 확인 👋",[new("C:\\fixture\\report.pdf","report.pdf")]),()=>{},Draft,Paste,()=>enterCount++);
   }
   check(enterCount==2&&writes.Count==4&&reads>4,$"{prefix} {(remote?"SSH":"local")} image+file+caption first attempt and consecutive send survive repaint with no duplicate paste");
  }
  int sent=0;bool blocked=Reject(()=>ImageInput.Deliver(["C:\\fixture\\0.png"],"caption",()=>{},(n,t)=>ImageInput.WaitDraft(()=>new("fixture","» PC draft",188,62,2,0,[]),n,t,()=>{},()=>{}),_=>sent++,()=>sent++));
  check(blocked&&sent==0,"attachments do not overwrite an actual existing draft");
  sent=0;int observations=0;
  blocked=Reject(()=>ImageInput.WaitDraft(()=>{observations++;return new("fixture","», redraw unavailable",188,62,2,58,[]);},0,"",()=>{},()=>{}));
  check(blocked&&observations==8,"persistent unreadable attachment composer stops before input with bounded reads");
 }
 static void AttachmentTarget(Action<bool,string> check){
  const string id="11111111-1111-4111-8111-111111111111",other="22222222-2222-4222-8222-222222222222";
  const string title="Fixture conversation",answer="A deliberately long, distinctive completed response for this isolated attachment fixture. The original question is outside this terminal viewport and the complete verified reply is still available to identify its owner.";
  var original=new Conversation(id,[new("user","","Original question outside the viewport",1),new("assistant","final",answer,2)],false,readOnly:true);
  var candidate=new LocalDaemonFeed.Candidate("fixture",original);
  var owned=new LocalDaemonFeed.Catalog("daemon",[candidate],true);
  var frame=new ConsoleFrame(title,"» Ask Codex to do anything\n? for shortcuts",240,2,2,0,[],"fixture-session");
  bool Proof(ConsoleFrame visible,LocalDaemonFeed.Catalog catalog,bool linked=true,string? name=id)=>
   LocalImageTarget.Evidence(LocalImageTarget.EvidenceFrame(visible),catalog,id,()=>linked,()=>name,out _);
  var completed=frame with{text="• "+answer+"\nWorked for 15s\n\n"+frame.text,cursorY=3,rows=5};
  check(Proof(completed,owned,false,null),"A U+00BB composer accepts the same unique completed original without a stored binding");
  check(LocalImageTarget.EvidenceFrame(frame with{text="» quoted text\n"+frame.text,cursorY=1}).text.StartsWith("» quoted text\n› "),"Only the live prompt marker is normalized, leaving quoted text unchanged");
  var duplicate=owned with{candidates=[candidate,new("other",original with{id=other})]};
  check(!Proof(completed,duplicate)&&!Proof(frame,owned with{candidates=[candidate,candidate]}),"Duplicate visible answers and duplicate original IDs cannot be resolved by title");
  check(Proof(frame,owned)&&!Proof(frame,owned,false)&&!Proof(frame,owned,true,null)&&!Proof(frame,owned,true,other)&&!Proof(frame,owned with{available=false}),
   "A scrolled-away transcript needs the same verified native binding, live original, complete catalog and unique current indexed title");
  check(!Proof(frame with{text="› A different submitted question\n"+frame.text,cursorY=1},owned)&&
   !Proof(frame with{text="PS C:\\fixture> "},owned)&&!Proof(frame with{text="Side from main thread\n"+frame.text,cursorY=1},owned)&&
   !Proof(frame with{text="» existing draft"},owned),"A different question, shell, side thread or PC draft cannot inherit the original attachment binding");
  string Name(string thread,string name)=>JsonSerializer.Serialize(new{id=thread,thread_name=name})+"\n";
  string? Indexed(string index)=>LocalImageTarget.IndexedThread("⠋ "+title+" | project",new StringReader(index));
  check(Indexed(Name(id,title))==id&&Indexed(Name(id,title)+Name(other,title))==null&&Indexed(Name(id,title)+Name(id,"renamed"))==null&&Indexed(Name(id,title)+"{}\n")==null,
   "Native title proof handles the activity glyph and rejects duplicate, obsolete and incomplete index entries");

  foreach(int count in Enumerable.Range(1,4)){
   int images=0,enters=0,probes=0,ownerChecks=0;long time=0;string caption="";
   var paths=Enumerable.Range(1,count).Select(i=>i+".png").ToArray();var output=new List<string>();
   ConsoleFrame Read(){
    if(images==0&&caption.Length==0)return frame;
    string draft="» "+string.Concat(Enumerable.Range(1,images).Select(i=>"[Image #"+i+"] "))+caption;
    return frame with{text=draft,cursorX=draft.Length};
   }
   var target=LocalImageTarget.Connect(Read,id,f=>f.session,LocalImageTarget.Blocked,_=>original,
    (f,_)=>++probes>=3&&Proof(f,owned),()=>true,()=>time,()=>time+=100,(_,writing)=>{if(writing)ownerChecks++;return true;});
   ImageInput.DeliverLocal(target,Read,paths,"한 번만",value=>{output.Add(value);if(value.EndsWith(".png",StringComparison.Ordinal))images++;else caption=value;},()=>enters++);
   check(probes==3&&time==200&&ownerChecks==count+2&&output.SequenceEqual(paths.Append("한 번만"))&&enters==1,
    $"A ready record with transient evidence loss recovers on the same click and checks ownership immediately before each of {count} photos, caption and Enter");
  }
  foreach(string change in new[]{"owner","console","shell","thread","draft"}){
   bool rejected=false;int writes=0,enter=0;long time=0;var visible=frame;
   var target=LocalImageTarget.Connect(()=>visible,id,f=>f.session,LocalImageTarget.Blocked,_=>original,(_,_)=>true,()=>true,()=>time,()=>time+=100,
    (_,writing)=>{
     if(!writing)return change!="thread"||writes==0;
     if(writes==0)return true;
     visible=change switch{"console"=>visible with{session="new-session"},"shell"=>visible with{text="PS C:\\fixture> "},"draft"=>visible with{text="» [Image #1] new draft"},_=>visible};
     return change!="owner";
    });
   try{ImageInput.DeliverLocal(target,()=>visible,["one.png"],"",_=>{writes++;visible=frame with{text="» [Image #1]",cursorX=12};},()=>enter++);}
   catch(IOException){rejected=true;}
   check(rejected&&writes==1&&enter==0,$"A changed {change} after a single paste cannot receive Enter or repeat the image");
  }
 }
 static void ColdPreparation(Action<bool,string> check){
  string thread="11111111-1111-4111-8111-111111111111";
  var record=new Conversation(thread,[],false);
  var frame=new ConsoleFrame("fixture","» Ask Codex to do anything",188,62,2,0,[],"console-start");
  foreach(int delay in new[]{0,6900,7100,11000,18000,28000}){
   long time=0;int pastes=0,enters=0;bool corroborated=false;
   LocalImageTarget.Connect(()=>frame,thread,f=>f.session,_=>false,_=>time>=delay?record:null,
    (_,id)=>corroborated=id==thread,()=>time>=delay,()=>time,()=>time+=100);
   ImageInput.Deliver(["one.png","two.png","three.png"],"caption",()=>{},(_,_)=>{},_=>pastes++,()=>enters++);
   check(corroborated&&time==delay&&pastes==4&&enters==1,$"Cold attachment catalog ready after {delay}ms completes the first submission once");
  }
  foreach(string failure in new[]{"never-ready","changed-console","shell","other-thread","ambiguous"}){
   long time=0;bool rejected=false;
   try{LocalImageTarget.Connect(()=>frame,thread,_=>failure=="changed-console"&&time>=400?"different-start":frame.session,
    _=>failure=="shell"&&time>=400,_=>time<500||failure=="never-ready"?null:failure=="other-thread"?record with{id="22222222-2222-4222-8222-222222222222"}:record,
    (_,_)=>failure!="ambiguous",()=>failure!="never-ready"&&time>=500,()=>time,()=>time+=100);
   }catch(IOException){rejected=true;}
   check(rejected&&time<=LocalImageTarget.PreparationMilliseconds,$"Preparation remains bounded and preserves original target rejection: {failure}");
  }
  check(LocalImageTarget.PreparationMilliseconds<LocalImageTarget.DeliverySeconds*1000,"Native attachment result deadline includes cold preparation and delivery");
 }
}
