// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 老秦进度管理软件贡献者

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace LaoQin.ProgressManager {
 public static class Tests {
  static List<string> passed=new List<string>();
  static void Check(bool value,string name){if(!value)throw new Exception("FAIL: "+name);passed.Add("PASS: "+name);}
  static void Fails(Action action,string name){bool failed=false;try{action();}catch{failed=true;}Check(failed,name);}
  static void VerifyTimelineNoteEdits(string folder){
   string directory=Path.Combine(folder,"timeline-note-store");
   using(var store=new Store(directory)){
    store.Commit(d=>{
     var task=d.Tasks[0];
     task.Note="旧版任务备注";
     Model.Record(d,task,"需求追加",task.Status,"旧版追加正文");
     Model.Record(d,task,"状态变更","待执行","自动变更明细","原备注");
     // 两个历史节点可以同一时间写入，编辑仍按时间线中所选的位置定位。
     task.History[0].At=task.History[1].At;
     var legacy=d.Tasks[1];
     legacy.History.Clear();
     legacy.Note="单独的旧版备注";
    });
    var original=store.Data.Tasks[0];
    var times=original.History.Select(h=>h.At).ToArray();
    store.Commit(d=>{
     var task=d.Tasks[0];
     Model.EditTimelineNote(task,0,"更新创建备注");
     Model.EditTimelineNote(task,1,"第一行\n第二行");
     Model.EditTimelineNote(task,2,"  ");
     Model.EditTimelineNote(d.Tasks[1],0,"更新旧版备注");
    });
    var updated=store.Data.Tasks[0];
    var notes=Model.TimelineEntries(updated).Select(h=>h.Note);
    Check(notes.SequenceEqual(new[]{"更新创建备注","第一行\n第二行",null})&&updated.History.Select(h=>h.At).SequenceEqual(times)&&updated.History[0].Detail=="自动变更明细"&&updated.History[1].Detail==""&&updated.Note==null,"原位修改时间线备注保留时间和自动明细，旧字段不会再次显示原正文");
    byte[] before=Store.Encode(store.Data);
    Fails(()=>store.Commit(d=>Model.EditTimelineNote(d.Tasks[0],1," ")),"拒绝清空追加需求正文");
    Fails(()=>store.Commit(d=>Model.EditTimelineNote(d.Tasks[0],0,new string('长',Model.ChangeNoteMaxLength+1))),"拒绝超长时间线备注");
    Fails(()=>store.Commit(d=>Model.EditTimelineNote(d.Tasks[0],3,"不存在")),"拒绝编辑不存在的时间线节点");
    Check(before.SequenceEqual(Store.Encode(store.Data))&&before.SequenceEqual(Store.Encode(LocalWorkspace.Read(store.FilePath))),"拒绝编辑后内存和本地文件均保持原内容");
   }
   using(var reopened=new Store(directory)){
    Check(Model.TimelineEntries(reopened.Data.Tasks[0])[1].Note=="第一行\n第二行"&&Model.TimelineEntries(reopened.Data.Tasks[1]).Single().Note=="更新旧版备注","重新打开工作区仍能读取修改后的多行备注与旧版备注");
   }
  }
  static void VerifyPersonDeletion(string folder){
   string directory=Path.Combine(folder,"person-delete-store");
   Directory.CreateDirectory(directory);
   var data=Model.Sample();
   var person=data.People[0];
   var legacy=data.People[1];
   legacy.Deleted=true;
   var otherProject=new Project{Id=Model.Id(),Name="共享人员的第二个项目"};
   data.Projects.Add(otherProject);
   var completed=data.Tasks[1];
   completed.ProjectId=otherProject.Id;
   completed.Status="已完成";
   var completedId=completed.Id;
   var active=data.Tasks[0];
   var activeId=active.Id;
   var legacyTaskId=data.Tasks.Single(task=>task.PersonId==legacy.Id).Id;
   string path=Path.Combine(directory,"workspace.sqlite3");
   LocalWorkspace.Create(path,data);

   using(var store=new Store(directory)){
    var migrated=LocalWorkspace.Read(path);
    var legacyTask=migrated.Tasks.Single(task=>task.Id==legacyTaskId);
    Check(migrated.People.All(candidate=>candidate.Id!=legacy.Id)&&legacyTask.PersonId==""&&legacyTask.Status=="待执行"&&legacyTask.History.Count==2,
     "首次打开 SQLite 会物理删除旧人员行，同时解除任务关联并保留历史");
    store.Commit(snapshot=>Model.DeletePerson(snapshot,person.Id));
    var saved=LocalWorkspace.Read(path);
    var savedActive=saved.Tasks.Single(task=>task.Id==activeId);
    var savedCompleted=saved.Tasks.Single(task=>task.Id==completedId);
    Check(saved.People.Count==2&&saved.People.All(candidate=>candidate.Id!=person.Id)&&saved.Tasks.Count==data.Tasks.Count,
     "物理删除人员后数据库中没有对应人员行，所有项目的任务都保留");
    Check(savedActive.PersonId==""&&savedActive.Status=="待执行"&&!Model.IsCurrentGanttTask(savedActive)&&savedActive.Start==active.Start&&savedActive.End==active.End,
     "删除负责人后执行中任务退回待执行，退出当前排期且保留计划日期");
    Check(savedCompleted.PersonId==""&&savedCompleted.Status=="已完成"&&Model.IsCurrentGanttTask(savedCompleted)&&savedCompleted.History[1].PersonName==person.Name,
     "跨项目的完成任务保留完成状态、历史计划及原负责人的时间线快照");
    Check(savedActive.History[0].Before=="执行中"&&savedActive.History[0].Detail.Contains(person.Name)&&savedActive.History[1].At==active.History[0].At,
     "负责人和排期变化写入独立时间线，原节点保留");
    Fails(()=>store.Commit(snapshot=>Model.DeletePerson(snapshot,person.Id)),"重复删除拒绝保存");
    Check(Store.Encode(saved).SequenceEqual(Store.Encode(LocalWorkspace.Read(path))),"重复删除后数据库及任务历史保持一致");
   }
   using(var reopened=new Store(directory)){
    Check(reopened.Data.Tasks.Single(task=>task.Id==legacyTaskId).History.Count==2,"再次打开不会重复迁移或增加时间线节点");
   }
  }
  public static void Run(string folder){
   Directory.CreateDirectory(folder);string data=Path.Combine(folder,"local-data-"+Guid.NewGuid().ToString("N"));string originalId,chosenId,pendingId,originalStart;
   TaskExportTests.Run(folder,Check,Fails);
   GanttDragTests.Run(folder,Check,Fails);
   GanttExportTests.Run(folder,Check);
   VerifyTimelineNoteEdits(folder);
   VerifyPersonDeletion(folder);
   Func<string,string,string,string,TaskItem> sortTask=(name,status,priority,at)=>new TaskItem{Name=name,Status=status,Priority=priority,History=String.IsNullOrEmpty(at)?new List<Change>():new List<Change>{new Change{Kind="创建任务",At=at,After=status}}};
   var sortStatuses=new[]{"已关闭","已完成","已暂停","待讨论","待执行","测试中","执行中"}.Select(s=>sortTask(s,s,"P0","2026-10-20T09:00:00+08:00")).ToList();
   Check(Model.OrderTaskList(sortStatuses).Select(t=>t.Status).SequenceEqual(new[]{"执行中","测试中","待执行","待讨论","已暂停","已完成","已关闭"}),"列表优先执行中、其次测试中，其余状态按工作优先顺序显示");
   var oldTask=sortTask("【A】旧任务","执行中","P0","2026-10-20T09:30:00+08:00");oldTask.Start="2026-10-01";oldTask.History.Insert(0,new Change{Kind="需求追加",At="2026-10-31T23:00:00+08:00",After="执行中"});
   var newTask=sortTask("【Z】新任务","执行中","P0","2026-10-20T02:00:00+00:00");newTask.Start="2026-11-30";
   var sorted=Model.OrderTaskList(new[]{sortTask("测试中P0","测试中","P0","2026-10-31T09:00:00+08:00"),sortTask("执行中P3","执行中","P3","2026-10-31T09:00:00+08:00"),oldTask,sortTask("执行中P1","执行中","P1","2026-10-31T09:00:00+08:00"),sortTask("无创建记录","执行中","P0",""),newTask}).Select(t=>t.Name);
   Check(sorted.SequenceEqual(new[]{"【Z】新任务","【A】旧任务","无创建记录","执行中P1","执行中P3","测试中P0"}),"列表依次按状态、P0至P3、真实创建时间倒序，更新记录、前缀与计划日期不干扰排序，缺失创建时间排后");
   Check(Model.ProgressStatuses.SequenceEqual(new[]{"待讨论","待执行","执行中","测试中","已完成"}),"列表工作优先排序不改变功能进度的正常流程顺序");
   var priorityData=Model.Sample();
   string legacyJson=System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(Store.Encode(priorityData)),"\"Priority\":(?:\"[^\"]*\"|null),?", "");
   Check(Store.Decode(Encoding.UTF8.GetBytes(legacyJson)).Tasks.All(t=>t.Priority=="P0"),"legacy JSON without priority defaults all tasks to P0");
   var priorityTasks=priorityData.Tasks.Take(4).ToList();
   for(int i=0;i<4;i++)priorityTasks[i].Priority=Model.Priorities[3-i];
   Check(Model.OrderTasks(priorityTasks).Select(t=>t.Priority).SequenceEqual(Model.Priorities),"same status sorts P0 through P3 ahead of prefix and dates");
   priorityTasks[0].Status="待执行";priorityTasks[0].Priority="P0";
   Check(Model.OrderTasks(priorityTasks).First()==priorityTasks[0],"status sorting takes precedence over priority");
   var priorityTarget=priorityTasks[1];Model.ReplaceSchedule(priorityData,priorityTarget.Id,new[]{priorityTarget.Id},DateTime.Today,DateTime.Today,priorityData.People[0].Id,"P2");
   Check(priorityTarget.Priority=="P2"&&priorityTarget.History[0].Priority=="P2"&&Store.Decode(Store.Encode(priorityData)).Tasks.First(t=>t.Id==priorityTarget.Id).Priority=="P2","Gantt priority edits persist in task, history and JSON");
   Model.ReplaceSchedule(priorityData,priorityTarget.Id,new[]{priorityTarget.Id},DateTime.Today,DateTime.Today,priorityData.People[0].Id);
   Check(priorityTarget.Priority=="P2","rescheduling preserves priority by default");
   Fails(()=>{var invalid=Store.Decode(Store.Encode(priorityData));invalid.Tasks[0].Priority="P4";Model.Check(invalid);},"reject priority outside P0 to P3");
   var scheduleData=Model.Sample();var originalSchedule=scheduleData.Tasks[0];var executingSchedule=scheduleData.Tasks[1];var pendingSchedule=scheduleData.Tasks[5];var untouchedSchedule=scheduleData.Tasks[2];int untouchedHistory=untouchedSchedule.History.Count;
   const string interruption="等待外部资料。\n收到后继续测试。";
   Model.ReplaceSchedule(scheduleData,originalSchedule.Id,new[]{executingSchedule.Id,pendingSchedule.Id},DateTime.Today,DateTime.Today.AddDays(3),scheduleData.People[0].Id,status:"测试中",note:"  "+interruption+"  ");
   Check(executingSchedule.Status=="测试中"&&pendingSchedule.Status=="测试中"&&executingSchedule.InGantt&&pendingSchedule.InGantt,"甘特图排期可统一修改选中任务的状态并保存排期");
   Check(executingSchedule.History.Any(h=>h.Kind=="状态变更"&&h.Before=="执行中"&&h.After=="测试中")&&pendingSchedule.History.Any(h=>h.Kind=="状态变更"&&h.Before=="待执行"&&h.After=="测试中"),"甘特图状态修改为每个任务保留准确的变更前后状态");
   Check(originalSchedule.Status=="执行中"&&!originalSchedule.InGantt&&untouchedSchedule.Status=="执行中"&&untouchedSchedule.History.Count==untouchedHistory,"统一修改状态只影响选中任务，替换退出的原任务和其他任务状态不变");
   var restoredSchedule=Store.Decode(Store.Encode(scheduleData));
   var restoredSelected=restoredSchedule.Tasks.Where(t=>t.Id==executingSchedule.Id||t.Id==pendingSchedule.Id);
   Check(restoredSelected.All(t=>t.History.Count(h=>h.Note==interruption&&h.Kind=="状态变更")==1&&t.History.Count(h=>h.Kind!="创建任务"&&h.Note!=null)==1&&t.History.Last().Note==executingSchedule.History.Last().Note)&&restoredSchedule.Tasks.Where(t=>t.Id==originalSchedule.Id||t.Id==untouchedSchedule.Id).All(t=>t.History.Where(h=>h.Kind!="创建任务").All(h=>h.Note==null)),"批量备注随每项任务的状态节点保存一次，JSON 往返保留换行和原创建备注");
   int changes=executingSchedule.History.Count(h=>h.Kind=="状态变更");Model.ReplaceSchedule(scheduleData,executingSchedule.Id,new[]{executingSchedule.Id},DateTime.Today,DateTime.Today.AddDays(3),scheduleData.People[0].Id);
   Check(executingSchedule.Status=="测试中"&&executingSchedule.History.Count(h=>h.Kind=="状态变更")==changes&&Store.Decode(Store.Encode(scheduleData)).Tasks.First(t=>t.Id==executingSchedule.Id).Status=="测试中","默认保持原状态且不重复记录无变化的状态，保存恢复正确");
   byte[] beforeInvalidStatus=Store.Encode(scheduleData);Fails(()=>Model.ReplaceSchedule(scheduleData,executingSchedule.Id,new[]{executingSchedule.Id},DateTime.Today,DateTime.Today,scheduleData.People[0].Id,status:"无效状态"),"排期拒绝无效目标状态");Check(beforeInvalidStatus.SequenceEqual(Store.Encode(scheduleData)),"无效目标状态不改变现有数据");
   string previousRange=Model.Range(executingSchedule);
   byte[] beforePartial=Store.Encode(scheduleData);Fails(()=>Model.ReplaceSchedule(scheduleData,executingSchedule.Id,new[]{executingSchedule.Id},null,DateTime.Today,scheduleData.People[0].Id),"拒绝只清空日期的一端");Check(beforePartial.SequenceEqual(Store.Encode(scheduleData)),"不完整时间范围不修改任务");
   Fails(()=>Model.ReplaceSchedule(scheduleData,executingSchedule.Id,new[]{pendingSchedule.Id},null,null,scheduleData.People[0].Id,note:new string('长',Model.ChangeNoteMaxLength+1)),"排期拒绝超长变更备注");
   Check(beforePartial.SequenceEqual(Store.Encode(scheduleData)),"备注校验失败不改变本次排期或时间线");
   Model.ReplaceSchedule(scheduleData,executingSchedule.Id,new[]{executingSchedule.Id,pendingSchedule.Id},null,null,scheduleData.People[0].Id,note:"等待新计划");
   Check(new[]{executingSchedule,pendingSchedule}.All(t=>t.Status=="测试中"&&!t.InGantt&&t.Start==""&&t.End==""&&!Model.IsCurrentGanttTask(t)),"批量清空计划日期，保留状态并退出甘特图");
   Check(executingSchedule.History[0].Kind=="清空计划时间"&&executingSchedule.History[0].Detail.Contains(previousRange)&&executingSchedule.History[0].Start==""&&untouchedSchedule.History.Count==untouchedHistory,"清空记录原计划且不修改未选任务");
   Check(executingSchedule.History[0].Note=="等待新计划"&&pendingSchedule.History[0].Note=="等待新计划","状态不变时，备注随清空计划时间的记录保存");
   Model.ReplaceSchedule(scheduleData,executingSchedule.Id,new[]{executingSchedule.Id},null,null,scheduleData.People[0].Id,status:"执行中");Model.Check(scheduleData);
   Check(Store.Decode(Store.Encode(scheduleData)).Tasks.Single(t=>t.Id==executingSchedule.Id).Status=="执行中"&&executingSchedule.Start=="","执行中允许暂不排期并可持久化");
   Fails(()=>{var invalid=Store.Decode(Store.Encode(scheduleData));invalid.Tasks.Single(t=>t.Id==executingSchedule.Id).PersonId="";Model.Check(invalid);},"执行中即使没有日期也必须有负责人");
   var timelineData=Model.Sample();var timelineTask=timelineData.Tasks[0];timelineTask.Note="";timelineTask.History.Clear();Model.Record(timelineData,timelineTask,"创建任务","","");timelineTask.History[0].At="2026-10-20T09:00:00+08:00";
   Check(!Model.HasTimelineNotes(timelineTask)&&Model.TimelineNodeCount(timelineTask)==1&&Model.DisplayNote(timelineTask.History[0])=="无","无备注的创建节点仍计数并显示无");
   Model.Record(timelineData,timelineTask,"需求追加",timelineTask.Status,"核实是否通过，进度如何");timelineTask.History[0].At="2026-10-21T11:00:00+08:00";
   Model.Record(timelineData,timelineTask,"状态变更","待执行","");timelineTask.History[0].At="2026-10-21T02:00:00+00:00";
   var chronological=Model.Timeline(timelineTask);Check(chronological.Select(h=>h.Kind).SequenceEqual(new[]{"创建任务","状态变更","需求追加"}),"timeline orders creation, status and requirement records by timestamp including offsets");
   Check(chronological[0].Kind=="创建任务"&&String.IsNullOrEmpty(timelineTask.Note),"creation remains in timeline without an initial requirement");
   var restoredTimeline=Store.Decode(Store.Encode(timelineData)).Tasks[0];Check(Model.Timeline(restoredTimeline).Last().Detail=="核实是否通过，进度如何"&&restoredTimeline.History.Count==3,"combined timeline preserves original and appended records through JSON round-trip");
   Check(Model.HasTimelineNotes(restoredTimeline)&&Model.TimelineNodeCount(restoredTimeline)==3&&Model.TimelineEntries(restoredTimeline).Last().Note=="核实是否通过，进度如何","旧需求追加内容沿用同一备注展示，节点数保持不变");
   var legacyDetails=new TaskItem{Note="旧版备注"};var legacyEntry=Model.TimelineEntries(legacyDetails).Single();Check(Model.HasTimelineNotes(legacyDetails)&&Model.TimelineNodeCount(legacyDetails)==1&&legacyEntry.At==null&&legacyEntry.Note==legacyDetails.Note,"没有创建时间的旧备注可见且不捏造时间");
   Model.Record(timelineData,legacyDetails,"需求追加","","后续补充");Check(Model.TimelineNodeCount(legacyDetails)==2,"旧版备注与追加记录均计入节点");
   Model.Record(timelineData,legacyDetails,"创建任务","","","创建说明");
   Check(Model.TimelineNodeCount(legacyDetails)==2&&Model.TimelineEntries(legacyDetails).Single(h=>h.Kind=="创建任务").Note=="旧版备注\n\n创建说明"&&legacyDetails.History[0].Note=="创建说明","旧备注和已有创建备注在同一个节点显示，原数据完整保留");
   Check(!Model.HasTimelineNotes(new TaskItem{Note=" \r\n "})&&Model.TimelineNodeCount(new TaskItem())==0,"空白备注与空历史分别显示无备注和零节点");
   using(var s=new Store(data)){
    Check(s.Data.Tasks.Count==16,"first-run sample and all local entities");Check(s.Data.Tasks.Count(t=>t.InGantt)==5,"five initial bars");
    originalId=s.Data.Tasks[0].Id;chosenId=s.Data.Tasks[1].Id;pendingId=s.Data.Tasks[5].Id;originalStart=s.Data.Tasks[0].Start;var a=DateTime.Today.AddDays(2);var b=a.AddDays(5);var person=s.Data.People[1].Id;
    Fails(()=>{using(var second=new Store(data)){}} ,"single-writer lock prevents lost updates");
    s.Commit(d=>Model.ReplaceSchedule(d,originalId,new[]{chosenId,pendingId},a,b,person));
    Check(!s.Data.Tasks[0].InGantt&&s.Data.Tasks[0].Start==originalStart,"replace removes original bar but preserves task and dates");
    Check(s.Data.Tasks.Count==16,"replacement does not delete any task");
    Check(s.Data.Tasks.First(t=>t.Id==pendingId).Status=="待执行","choosing pending task preserves its status");
    Check(s.Data.Tasks.Where(t=>t.Id==chosenId||t.Id==pendingId).All(t=>t.InGantt&&t.Start==Model.Date(a)&&t.End==Model.Date(b)&&t.PersonId==person),"multi-select applies inclusive dates and person to all chosen tasks");
    Check(s.Data.Tasks[0].History[0].Kind=="退出本次排期","original exit recorded in timeline");
    Check(s.Data.Tasks.First(t=>t.Id==pendingId).History[0].Kind=="调整甘特图排期","selected tasks receive schedule history");
    Check(s.Data.Tasks.All(t=>t.History.All(h=>DateTimeOffset.Parse(h.At)!=default(DateTimeOffset))),"timestamps contain parseable offset and date-time");
    byte[] before=Store.Encode(s.Data);Fails(()=>s.Commit(d=>Model.ReplaceSchedule(d,chosenId,new[]{pendingId},b,a,person)),"reject reversed date range");Check(before.SequenceEqual(Store.Encode(s.Data))&&before.SequenceEqual(Store.Encode(LocalWorkspace.Read(s.FilePath))),"rejected transaction leaves memory and disk unchanged");
    Fails(()=>s.Commit(d=>Model.ReplaceSchedule(d,chosenId,new string[0],a,b,person)),"reject empty task selection");
    Fails(()=>s.Commit(d=>{d.Tasks[0].Status="invalid";}),"reject unknown status");
    string backup=Path.Combine(folder,"完整备份.json");s.Backup(backup);s.Commit(d=>d.Tasks[0].Name="A < & B \" 中文任务");Check(s.Data.Tasks[0].Name.Contains("中文"),"unicode and XML-sensitive characters round-trip in JSON");s.Restore(backup);Check(s.Data.Tasks[0].Name=="知识库对接","complete backup restore");
    s.Commit(d=>{var t=d.Tasks[2];string old=t.Status;t.Status="已暂停";Model.Record(d,t,"状态变更",old,"测试状态变更记录",interruption);});Check(s.Data.Tasks[2].History[0].Before=="执行中"&&s.Data.Tasks[2].History[0].After=="已暂停","before and after status retained in timeline");
    Exporter.Xml(Path.Combine(folder,"项目导出.xml"),s.Data,s.Data.CurrentProjectId);var xml=XDocument.Load(Path.Combine(folder,"项目导出.xml"));Check(xml.Descendants("Task").Count()==16&&xml.Descendants("Change").Count()>16,"XML contains all tasks and complete timelines");
    var exportedPause=xml.Descendants("Change").Single(c=>(string)c.Element("AfterStatus")=="已暂停");
    Check((string)exportedPause.Element("Note")==interruption&&(string)exportedPause.Element("Detail")=="测试状态变更记录","XML 分开导出变更备注与自动明细");
    Check(!xml.Descendants("Task").Elements("Note").Any()&&xml.Descendants("Change").Any(c=>(string)c.Element("Note")=="无")&&xml.Descendants("Change").Any(c=>(string)c.Element("Kind")=="创建任务"&&(string)c.Element("Note")=="示例任务，可直接编辑或删除。"),"XML 的备注统一随时间线节点导出，空备注显示无");
    var tasks=GanttView.Order(s.Data,s.Data.Tasks.Where(t=>t.InGantt),true);var chart=Exporter.Chart(tasks,tasks.Min(t=>Model.Parse(t.Start)),tasks.Max(t=>Model.Parse(t.End)));Exporter.Pdf(Path.Combine(folder,"甘特图.pdf"),s.Data,chart);Exporter.Png(Path.Combine(folder,"甘特图.png"),s.Data,chart);Check(File.ReadAllBytes(Path.Combine(folder,"甘特图.pdf")).Take(5).SequenceEqual(Encoding.ASCII.GetBytes("%PDF-")),"PDF file header");Check(new FileInfo(Path.Combine(folder,"甘特图.png")).Length>20000,"high-resolution PNG");
    var large=Enumerable.Range(0,25).Select(i=>new TaskItem{Id=Model.Id(),Name="跨月长任务 "+(i+1),PersonId=person,Status="执行中",Start=Model.Date(a),End=Model.Date(a.AddDays(35)),InGantt=true}).ToList();var complete=Exporter.Chart(large,a,a.AddDays(35));Check(complete.Days==36&&complete.Tasks.Count==25,"跨月与多任务导出为一张完整图表");Exporter.Pdf(Path.Combine(folder,"完整长甘特图.pdf"),s.Data,complete);Exporter.Png(Path.Combine(folder,"完整长甘特图.png"),s.Data,complete);
    s.Commit(d=>d.Tasks[0].Note="重启持久化验证");
   }
   using(var reopened=new Store(data)){Check(reopened.Data.Tasks[0].Note=="重启持久化验证","restart reloads persisted edits");Check(!reopened.Data.Tasks[0].InGantt,"excluded original remains excluded after restart");}
   string oldDamaged=Path.Combine(folder,"legacy-damaged"),oldMissing=Path.Combine(folder,"legacy-missing");
   Directory.CreateDirectory(oldDamaged);Directory.CreateDirectory(oldMissing);
   var legacyBackup=Store.Encode(LocalWorkspace.Read(Path.Combine(data,"workspace.sqlite3")));
   File.WriteAllBytes(Path.Combine(oldDamaged,"data.json.bak"),legacyBackup);File.WriteAllBytes(Path.Combine(oldMissing,"data.json.bak"),legacyBackup);
   File.WriteAllText(Path.Combine(oldDamaged,"data.json"),"damaged-json");
   using(var recovered=new Store(oldDamaged)){Check(recovered.RecoveryMessage.Length>0&&recovered.Data.Tasks.Count==16,"migrate corrupt legacy JSON from its backup");Check(File.ReadAllText(Path.Combine(oldDamaged,"data.json"))=="damaged-json","legacy source stays intact");}
   using(var missing=new Store(oldMissing)){Check(missing.RecoveryMessage.Length>0&&missing.Data.Tasks.Count==16,"migrate backup when legacy primary is missing");}
   string all=Path.Combine(folder,"全部数据.json"),sourceDir=Path.Combine(folder,"import-source"),targetDir=Path.Combine(folder,"import-target"),migratedDir=Path.Combine(folder,"migrated-data");byte[] sourceBytes;
   using(var source=new Store(sourceDir)){
    source.Commit(d=>{var project=new Project{Id=Model.Id(),Name="第二个项目"};d.Projects.Add(project);d.CurrentProjectId=project.Id;var legacyPerson=new Person{Id=Model.Id(),Name="历史人员",Deleted=true};d.People.Add(legacyPerson);var task=new TaskItem{Id=Model.Id(),ProjectId=project.Id,Name="额外项目任务",Status="待讨论",PersonId=legacyPerson.Id,Start="",End="",Note="完整数据导入验证",InGantt=false};Model.Record(d,task,"创建任务","","跨电脑完整迁移");d.Tasks.Add(task);});source.Backup(all);sourceBytes=File.ReadAllBytes(all);
    File.WriteAllBytes(Path.Combine(sourceDir,"data.json"),sourceBytes);
    using(var target=new Store(targetDir)){
     target.Commit(d=>d.Tasks[0].Name="目标电脑原有任务");string safety=target.ImportAll(all);
     Check(target.Data.Projects.Count==2&&target.Data.Tasks.Count==17,"full import includes tasks across every project");Check(target.Data.People.Count==4&&target.Data.People.All(p=>!p.Deleted),"旧版备份中的已删除人员不会重新导入");Check(target.Data.Tasks.Sum(t=>t.History.Count)==18&&target.Data.Tasks.Count(t=>t.InGantt)==5,"导入保留所有既有历史和有效排期，仅补负责人变更记录");Check(target.Data.Projects.First(p=>p.Id==target.Data.CurrentProjectId).Name=="第二个项目","full import retains active project");Check(Store.Decode(File.ReadAllBytes(safety)).Tasks[0].Name=="目标电脑原有任务","import creates independent complete pre-import backup");
     var imported=target.Data.Tasks.Single(t=>t.Name=="额外项目任务");
     Check(imported.PersonId==""&&imported.Status=="待讨论"&&imported.History[1].PersonName=="历史人员"&&sourceBytes.SequenceEqual(File.ReadAllBytes(all)),"导入解绑旧负责人并保留任务历史及原备份内容");
     string invalid=Path.Combine(folder,"invalid-import.json");File.WriteAllText(invalid,"not-json");byte[] unchanged=Store.Encode(target.Data);Fails(()=>target.ImportAll(invalid),"invalid full import rejected");Check(unchanged.SequenceEqual(Store.Encode(target.Data))&&unchanged.SequenceEqual(Store.Encode(LocalWorkspace.Read(target.FilePath))),"invalid import leaves current data untouched");
    }
    Fails(()=>{using(var locked=new Store(migratedDir,sourceDir)){}},"legacy migration refuses a workspace still being edited");
   }
   using(var migrated=new Store(migratedDir,sourceDir)){Check(migrated.Data.Tasks.Count==17&&migrated.Data.People.Count==4&&migrated.RecoveryMessage.Length>0,"旧 JSON 工作区首次启动时迁移，旧删除人员不进入新库");Check(sourceBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(sourceDir,"data.json"))),"legacy migration leaves original data file untouched");}
   var many=Model.Sample();many.Tasks.Clear();for(int i=0;i<3000;i++){var t=new TaskItem{Id=Model.Id(),ProjectId=many.CurrentProjectId,Name="大数据量任务 "+i,Status="待讨论",PersonId="",Start="",End="",Note="本地完整导入导出容量验证"};Model.Record(many,t,"创建任务","","");many.Tasks.Add(t);}Check(Store.Decode(Store.Encode(many)).Tasks.Count==3000,"large full-data round-trip with 3000 tasks and timelines");
   var invalidHistory=Model.Sample();invalidHistory.Tasks[0].History[0].At="invalid timestamp";Fails(()=>Store.Decode(Store.Encode(invalidHistory)),"reject imported timeline with invalid timestamp");
   string zeroDir=Path.Combine(folder,"zero-projects"),emptyFile=Path.Combine(folder,"零项目全部数据.json"),retainedId="";
   using(var zero=new Store(zeroDir)){
    string removed=zero.Data.CurrentProjectId;var removedTasks=new HashSet<string>(zero.Data.Tasks.Select(t=>t.Id));retainedId=Model.Id();string retainedTask=Model.Id();zero.Commit(d=>{d.Projects.Add(new Project{Id=retainedId,Name="保留项目"});var task=new TaskItem{Id=retainedTask,ProjectId=retainedId,Name="不能被误删的任务",Status="执行中",PersonId=d.People[0].Id,Start=Model.Date(DateTime.Today),End=Model.Date(DateTime.Today.AddDays(3)),InGantt=true,Note="跨项目删除隔离验证"};Model.Record(d,task,"创建任务","","");d.Tasks.Add(task);});
    zero.Commit(d=>Model.DeleteProject(d,removed));Check(zero.Data.Projects.Count==1&&!zero.Data.Tasks.Any(t=>removedTasks.Contains(t.Id)),"project deletion cascades to every owned task");Check(zero.Data.Tasks.Count==1&&zero.Data.Tasks[0].Id==retainedTask&&zero.Data.Tasks[0].InGantt&&zero.Data.Tasks[0].History.Count==1,"project deletion preserves other project schedules and histories");Check(zero.Data.CurrentProjectId==retainedId,"deleting current project selects a remaining project");Check(zero.Data.People.Count==4,"global shared people preserved after deleting a project");
    Check(!Encoding.UTF8.GetString(Store.Encode(LocalWorkspace.Read(zero.FilePath))).Contains(removed),"deleted project and embedded data removed from current data file");Fails(()=>zero.Commit(d=>Model.DeleteProject(d,removed)),"reject deleting nonexistent project");
    zero.Commit(d=>Model.DeleteProject(d,retainedId));Check(zero.Data.Projects.Count==0&&zero.Data.Tasks.Count==0&&String.IsNullOrEmpty(zero.Data.CurrentProjectId),"last project can be deleted with no orphan tasks or active project");Check(!Encoding.UTF8.GetString(Store.Encode(LocalWorkspace.Read(zero.FilePath))).Contains(retainedTask),"last project task schedule and timeline removed from current file");zero.Backup(emptyFile);Check(Store.Decode(File.ReadAllBytes(emptyFile)).Projects.Count==0,"zero-project complete export remains a valid file");
   }
   using(var reopenedEmpty=new Store(zeroDir)){Check(reopenedEmpty.Data.Projects.Count==0&&reopenedEmpty.Data.Tasks.Count==0,"empty workspace persists after restart without reseeding sample");reopenedEmpty.Commit(d=>{var p=new Project{Id=Model.Id(),Name="从零重新开始"};d.Projects.Add(p);d.CurrentProjectId=p.Id;});Check(reopenedEmpty.Data.Projects.Count==1&&reopenedEmpty.Data.CurrentProjectId==reopenedEmpty.Data.Projects[0].Id,"new project can be added after all projects are removed");}
   using(var emptyImport=new Store(Path.Combine(folder,"empty-import-target"))){emptyImport.ImportAll(emptyFile);Check(emptyImport.Data.Projects.Count==0&&emptyImport.Data.Tasks.Count==0,"complete import accepts zero-project workspace");var bad=Store.Decode(Store.Encode(emptyImport.Data));var orphan=new TaskItem{Id=Model.Id(),ProjectId="missing",Name="孤立任务",Status="待讨论",PersonId="",Start="",End=""};Model.Record(bad,orphan,"创建任务","","");bad.Tasks.Add(orphan);Fails(()=>Model.Check(bad),"zero-project schema rejects orphan tasks");}
   File.WriteAllLines(Path.Combine(folder,"测试结果.txt"),passed,Encoding.UTF8);
  }
 }
}
