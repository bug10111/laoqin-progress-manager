// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 老秦进度管理软件贡献者

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Automation;

namespace LaoQin.ProgressManager {
 public static class Ui {
  internal static Action<Window> TestDialogReady;
  internal static readonly double SystemPixelsPerDip=VisualTreeHelper.GetDpi(new DrawingVisual()).PixelsPerDip;
  public static Brush Ink=B("#202B40"),Muted=B("#7B8597"),Line=B("#E8ECF3"),Brand=B("#4D65E6"),BrandSoft=B("#EDF0FF"),Bg=B("#F7F8FC"),Side=B("#F0F3F9");
  public static Brush B(string c){return (Brush)new BrushConverter().ConvertFromString(c);}
  public static void Init(){
   string x=@"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
   <Style TargetType='Window'><Setter Property='FontFamily' Value='Microsoft YaHei UI, Segoe UI'/><Setter Property='FontSize' Value='13'/><Setter Property='Foreground' Value='#202B40'/><Setter Property='Background' Value='#F7F8FC'/></Style>
   <Style TargetType='Button'><Setter Property='Padding' Value='14,9'/><Setter Property='Background' Value='White'/><Setter Property='Foreground' Value='#202B40'/><Setter Property='BorderBrush' Value='#E3E8F2'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Cursor' Value='Hand'/><Setter Property='HorizontalContentAlignment' Value='Center'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.83'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#4D65E6'/><Setter TargetName='b' Property='BorderThickness' Value='2'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
   <Style TargetType='TextBox'><Setter Property='Padding' Value='10,9'/><Setter Property='BorderBrush' Value='#E3E8F2'/><Setter Property='Background' Value='White'/><Setter Property='Foreground' Value='#202B40'/><Setter Property='SelectionBrush' Value='#B9C4FF'/></Style>
   <Style TargetType='ComboBox'><Setter Property='Padding' Value='10,8'/><Setter Property='MinHeight' Value='36'/><Setter Property='Background' Value='White'/><Setter Property='BorderBrush' Value='#E3E8F2'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'><Grid><ToggleButton Focusable='False' IsChecked='{Binding IsDropDownOpen,Mode=TwoWay,RelativeSource={RelativeSource TemplatedParent}}'><ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='White' BorderBrush='#E3E8F2' BorderThickness='1' CornerRadius='6'><Grid><TextBlock Text='⌄' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,11,3' Foreground='#7B8597'/></Grid></Border></ControlTemplate></ToggleButton.Template></ToggleButton><ContentPresenter IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='11,7,29,7' VerticalAlignment='Center'/><Popup Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False'><Border Background='White' BorderBrush='#E3E8F2' BorderThickness='1' CornerRadius='6' MinWidth='{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}' Padding='5'><ScrollViewer MaxHeight='300'><ItemsPresenter/></ScrollViewer></Border></Popup></Grid></ControlTemplate></Setter.Value></Setter></Style>
   <Style TargetType='ComboBoxItem'><Setter Property='Padding' Value='10,8'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'><Border x:Name='b' Padding='{TemplateBinding Padding}' Background='White' CornerRadius='4'><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='#EDF0FF'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='#EDF0FF'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
   <Style TargetType='CheckBox'><Setter Property='Margin' Value='0,6'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='Cursor' Value='Hand'/></Style>
   <DataTemplate x:Key='TaskPersonOptionTemplate'><TextBlock Text='{Binding Label, Mode=OneWay}' TextTrimming='CharacterEllipsis'/></DataTemplate>
   </ResourceDictionary>";
   Application.Current.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(x));
  }
  public static TextBlock Text(string s,double size=13,Brush color=null,bool bold=false){return new TextBlock{Text=s??"",FontSize=size,Foreground=color??Ink,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};}
  public static TextBlock Ellipsis(string s,double size=13,Brush color=null,bool bold=false){var t=Text(s,size,color,bold);t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;t.ToolTip=s;return t;}
  static Button MakeButton(string text,bool primary){var b=new Button{Content=text,Background=primary?Brand:Brushes.White,Foreground=primary?Brushes.White:Ink,BorderBrush=primary?Brand:Line,Margin=new Thickness(0),VerticalAlignment=VerticalAlignment.Center};AutomationProperties.SetName(b,text);return b;}
  public static Button Button(string text,Action action,bool primary=false){var b=MakeButton(text,primary);b.Click+=(s,e)=>Try(action);return b;}
  internal static Button ButtonAsync(string text,Window owner,Func<Task> action,bool primary=false){
   var button=MakeButton(text,primary);
   button.Click+=async (s,e)=>await TryAsync(owner,action);
   return button;
  }
  internal static async Task TryAsync(Window owner,Func<Task> action){
   if(!owner.IsEnabled)return;
   owner.IsEnabled=false;
   Exception failure=null;
   try{await action();}
   catch(Exception error){failure=error;}
   finally{owner.IsEnabled=true;}
   if(failure!=null)MessageBox.Show(failure.Message,"老秦",MessageBoxButton.OK,MessageBoxImage.Warning);
  }
  public static void Try(Action a){try{a();}catch(Exception ex){MessageBox.Show(ex.Message,"老秦",MessageBoxButton.OK,MessageBoxImage.Warning);}}
  public static StackPanel Stack(bool horizontal=false){return new StackPanel{Orientation=horizontal?Orientation.Horizontal:Orientation.Vertical};}
  public static Border Card(UIElement child,double pad=16){return new Border{Child=child,Background=Brushes.White,BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(pad)};}
  public static Brush StatusInk(string s){return s=="执行中"?Brand:s=="待执行"?B("#A8742B"):s=="测试中"?B("#167D99"):s=="已完成"?B("#258871"):s=="已暂停"?B("#8065AC"):Muted;}
  public static Brush StatusFill(string s){return s=="执行中"?BrandSoft:s=="待执行"?B("#FCF3E4"):s=="测试中"?B("#E8F5FA"):s=="已完成"?B("#EAF6F0"):s=="已暂停"?B("#F0ECF9"):Side;}
  public static Border Badge(string status){return new Border{Child=Text("●  "+status,11,StatusInk(status)),Background=StatusFill(status),CornerRadius=new CornerRadius(5),Padding=new Thickness(7,4,7,4),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};}
  public static WrapPanel TaskInfoTags(TaskItem task){
   var row=new WrapPanel{Margin=new Thickness(0,5,0,0)};bool hasDetails=Model.HasTimelineNotes(task);int nodes=Model.TimelineNodeCount(task);
   var details=new Border{Child=Text(hasDetails?"有备注":"无备注",11,hasDetails?Brand:Muted),Background=hasDetails?BrandSoft:Side,CornerRadius=new CornerRadius(4),Padding=new Thickness(6,2,6,2),Margin=new Thickness(0,0,6,2),ToolTip=hasDetails?"已填写备注，可通过“查看”阅读。":"未填写备注；后续补充内容请查看任务时间线。"};
   var timeline=new Border{Child=Text(nodes+" 节点",11,nodes>0?Brand:Muted),Background=nodes>0?BrandSoft:Side,CornerRadius=new CornerRadius(4),Padding=new Thickness(6,2,6,2),Margin=new Thickness(0,0,6,2),ToolTip="时间线共 "+nodes+" 个节点，包含创建、备注、追加需求和变更记录；其中 "+task.History.Count(h=>h.Kind=="需求追加")+" 条追加需求。"};
   row.Children.Add(details);row.Children.Add(timeline);return row;
  }
  public static Brush PriorityInk(string p){return B(p=="P0"?"#BE3445":p=="P1"?"#AE610F":p=="P2"?"#3267BE":"#64748B");}
  public static Brush PriorityFill(string p){return B(p=="P0"?"#FDECEF":p=="P1"?"#FFF2DE":p=="P2"?"#EAF2FF":"#EEF1F5");}
  public static Border PriorityBadge(string p){return new Border{Child=Text(p,11,PriorityInk(p),true),Background=PriorityFill(p),CornerRadius=new CornerRadius(4),Padding=new Thickness(6,2,6,2),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,ToolTip="优先级 "+p};}
  public static FrameworkElement TaskTitle(string name,string priority,double size=13){var row=new DockPanel{LastChildFill=true,HorizontalAlignment=HorizontalAlignment.Left};var badge=PriorityBadge(priority);badge.Margin=new Thickness(7,0,0,0);DockPanel.SetDock(badge,Dock.Right);row.Children.Add(badge);row.Children.Add(Ellipsis(name,size,null,true));return row;}
  public static ComboBox PriorityPicker(ComboBox picker){
   string triggers="";foreach(var p in Model.Priorities)triggers+="<DataTrigger Binding='{Binding}' Value='"+p+"'><Setter TargetName='badge' Property='Background' Value='"+PriorityFill(p)+"'/><Setter TargetName='badge' Property='Padding' Value='6,2'/><Setter TargetName='text' Property='Foreground' Value='"+PriorityInk(p)+"'/><Setter TargetName='text' Property='FontWeight' Value='SemiBold'/></DataTrigger>";
   picker.ItemTemplate=(DataTemplate)XamlReader.Parse("<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'><Border x:Name='badge' CornerRadius='4' HorizontalAlignment='Left'><TextBlock x:Name='text' Text='{Binding}' FontSize='11'/></Border><DataTemplate.Triggers>"+triggers+"</DataTemplate.Triggers></DataTemplate>");return picker;
  }
  public static Border Rule(){return new Border{Height=1,Background=Line,Margin=new Thickness(0,15,0,15)};}
  public static void Margin(FrameworkElement el,double bottom=12){el.Margin=new Thickness(0,0,0,bottom);}
  public static void Label(Panel p,string caption,UIElement field){var t=Text(caption,12);t.Margin=new Thickness(0,16,0,7);p.Children.Add(t);p.Children.Add(field);}
  public static Window Dialog(Window owner,string title,double width=480){var w=new Window{Owner=owner,Title=title,Width=width,SizeToContent=SizeToContent.Height,MaxHeight=850,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Background=Brushes.White};w.Loaded+=(s,e)=>{if(TestDialogReady!=null)w.Dispatcher.BeginInvoke(new Action(()=>TestDialogReady(w)),System.Windows.Threading.DispatcherPriority.ApplicationIdle);};return w;}
  public static string Prompt(Window owner,string title,string label,string initial=""){
   var w=Dialog(owner,title,400);var panel=Stack();panel.Margin=new Thickness(24);var input=new TextBox{Text=initial,MaxLength=120};Label(panel,label,input);string result=null;var row=Stack(true);row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,20,0,0);var cancel=Button("取消",()=>w.Close());cancel.Margin=new Thickness(0,0,8,0);row.Children.Add(cancel);row.Children.Add(Button("确定",()=>{if(String.IsNullOrWhiteSpace(input.Text))throw new InvalidOperationException("请输入名称。");result=input.Text.Trim();w.DialogResult=true;},true));panel.Children.Add(row);w.Content=panel;w.Loaded+=(s,e)=>{input.Focus();input.SelectAll();};w.ShowDialog();return result;
  }
  public static Popup Popup(Button anchor,UIElement child,double width=300){var p=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true,HorizontalOffset=0,VerticalOffset=5};p.Child=new Border{Background=Brushes.White,BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Width=width,Padding=new Thickness(9),Child=child};return p;}
 }
 public class Choice {public string Id;public string Label;public string Priority;public string Detail;}
 public class MultiPicker:Grid {
  public HashSet<string> Selected=new HashSet<string>();public Action Changed;List<Choice> choices;Button button;Popup popup;string label;bool searchable,filterMode;readonly int summaryNameLimit;string searchText="";
  internal Func<string,Task> PreviewChoiceAsync;
  public MultiPicker(string caption,IEnumerable<Choice> options,IEnumerable<string> selected,bool searchable=false,bool filterMode=false,int summaryNameLimit=15){label=caption;this.searchable=searchable;this.filterMode=filterMode;this.summaryNameLimit=summaryNameLimit;choices=options.ToList();Selected=new HashSet<string>(selected??new string[0]);button=Ui.Button("",()=>{Build();popup.IsOpen=!popup.IsOpen;});button.HorizontalContentAlignment=HorizontalAlignment.Left;button.MinWidth=filterMode?0:140;button.MinHeight=filterMode?36:0;Children.Add(button);popup=Ui.Popup(button,new Grid(),filterMode?230:360);Update();}
  void Update(){string names=String.Join("、",choices.Where(x=>Selected.Contains(x.Id)).Select(x=>x.Label));string value=filterMode&&Selected.Count==choices.Count?"全部":Selected.Count==0?"未选择":Selected.Count<=2&&names.Length<=summaryNameLimit?names:"已选 "+Selected.Count+" 项";button.Content=(filterMode?"":label+"：")+value+"  ⌄";button.ToolTip=Selected.Count==0?"未选择任何选项":names;var selected=choices.Where(x=>Selected.Contains(x.Id)).ToList();if(!filterMode&&selected.Count==1&&selected[0].Priority!=null){var title=Ui.TaskTitle(selected[0].Label,selected[0].Priority,12);title.MaxWidth=290;button.Content=title;}AutomationProperties.SetName(button,label+"多选下拉");}
  public void SetOptions(IEnumerable<Choice> options,bool restrict){choices=options.ToList();if(restrict)Selected.IntersectWith(choices.Select(x=>x.Id));Update();if(popup.IsOpen)Build();}
  public void SelectAll(){foreach(var item in FilteredChoices())Selected.Add(item.Id);Update();if(popup.IsOpen)Build();if(Changed!=null)Changed();}
  public void SetSelected(IEnumerable<string> selected){Selected=new HashSet<string>(selected??new string[0]);Update();if(popup.IsOpen)Build();}
  internal FrameworkElement Preview(){Build();return (FrameworkElement)popup.Child;}
  List<Choice> FilteredChoices(){if(!searchable||String.IsNullOrWhiteSpace(searchText))return choices;return choices.Where(x=>(x.Label??"").IndexOf(searchText,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();}
  void Build(){
   var panel=Ui.Stack();TextBox search=null;TextBlock placeholder=null;
   if(searchable){
    var searchRow=new Grid{Margin=new Thickness(0,0,0,8)};var inputFrame=new Grid();search=new TextBox{Text=searchText,MinHeight=34,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="按任务名称包含关键字搜索"};placeholder=Ui.Text("按任务名称模糊搜索",12,Ui.Muted);placeholder.Margin=new Thickness(10,0,0,0);placeholder.IsHitTestVisible=false;placeholder.Visibility=String.IsNullOrEmpty(searchText)?Visibility.Visible:Visibility.Collapsed;inputFrame.Children.Add(search);inputFrame.Children.Add(placeholder);searchRow.Children.Add(inputFrame);panel.Children.Add(searchRow);
   }
   var head=new DockPanel{Margin=new Thickness(0,0,0,7),LastChildFill=true};var actions=Ui.Stack(true);DockPanel.SetDock(actions,Dock.Right);var all=Ui.Button("全选",()=>SelectAll());all.Padding=new Thickness(10,6,10,6);all.ToolTip=searchable?"选择当前搜索结果":"选择全部选项";var none=Ui.Button("清空",()=>{Selected.Clear();Update();Build();if(Changed!=null)Changed();});none.Padding=new Thickness(10,6,10,6);none.Margin=new Thickness(6,0,0,0);none.ToolTip="清空所有已选项";actions.Children.Add(all);actions.Children.Add(none);head.Children.Add(actions);if(filterMode)head.Children.Add(Ui.Text(label+" · 可多选",11,Ui.Muted));var summary=searchable?Ui.Text("",11,Ui.Muted):null;if(summary!=null)head.Children.Add(summary);panel.Children.Add(head);
   var rows=Ui.Stack();Action renderMatches=null;renderMatches=()=>{rows.Children.Clear();var matches=FilteredChoices();if(summary!=null)summary.Text="匹配 "+matches.Count+" 项";foreach(var item in matches){var local=item;UIElement content=Ui.Text(item.Label,12);if(filterMode&&item.Priority!=null)content=Ui.PriorityBadge(item.Priority);else if(item.Priority!=null){var info=Ui.Stack();info.Children.Add(Ui.TaskTitle(item.Label,item.Priority,12));if(item.Detail!=null)info.Children.Add(Ui.Text(item.Detail,11,Ui.Muted));content=info;}var cb=new CheckBox{Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,IsChecked=Selected.Contains(item.Id),Padding=new Thickness(3,5,3,5)};AutomationProperties.SetName(cb,item.Label);cb.Click+=(s,e)=>{if(cb.IsChecked==true)Selected.Add(local.Id);else Selected.Remove(local.Id);Update();if(Changed!=null)Changed();};if(PreviewChoiceAsync==null)rows.Children.Add(cb);
    else{
     var row=new DockPanel();cb.Content=null;DockPanel.SetDock(cb,Dock.Left);row.Children.Add(cb);
     var owner=Window.GetWindow(this);
     var link=Ui.ButtonAsync(item.Label,owner,async ()=>{
      popup.IsOpen=false;
      try{await PreviewChoiceAsync(local.Id);}
      finally{if(owner.IsVisible){Build();popup.IsOpen=true;}}
     });
     link.HorizontalContentAlignment=HorizontalAlignment.Left;link.BorderThickness=new Thickness(0);link.Foreground=Ui.Brand;
     row.Children.Add(link);rows.Children.Add(row);
    }}if(matches.Count==0)rows.Children.Add(Ui.Text(searchable&&!String.IsNullOrWhiteSpace(searchText)?"没有匹配的任务":"没有符合筛选条件的任务",12,Ui.Muted));};if(search!=null)search.TextChanged+=(s,e)=>{searchText=search.Text.Trim();placeholder.Visibility=String.IsNullOrEmpty(search.Text)?Visibility.Visible:Visibility.Collapsed;if(renderMatches!=null)renderMatches();};renderMatches();panel.Children.Add(new ScrollViewer{Content=rows,MaxHeight=270,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});var done=Ui.Button("完成",()=>popup.IsOpen=false,true);done.Margin=new Thickness(0,8,0,0);panel.Children.Add(done);((Border)popup.Child).Child=panel;
  }
 }
 public class EntityPicker:Grid {
  Store store;Window owner;bool project;string current;Button button;Popup popup;Func<string,Task> changed;bool manager;bool allowClear;
  public string SelectedId {get{return current;}}
  internal Task AddNewAsync(){return AddAsync();}
  internal FrameworkElement Preview(){Build();return (FrameworkElement)popup.Child;}
  public EntityPicker(Store s,Window w,bool isProject,string selected,Func<string,Task> onChanged,bool manageOnly=false,bool allowClear=false){store=s;owner=w;project=isProject;current=selected;changed=onChanged;manager=manageOnly;this.allowClear=allowClear&&!isProject&&!manageOnly;button=Ui.Button("",()=>{Build();popup.IsOpen=!popup.IsOpen;});button.HorizontalContentAlignment=HorizontalAlignment.Left;Children.Add(button);popup=Ui.Popup(button,new Grid(),285);Update();}
  void Update(){
   string label=project
    ?store.Data.Projects.Find(x=>x.Id==current)?.Name
    :store.Data.People.Find(x=>x.Id==current&&!x.Deleted)?.Name;
   button.Content=manager?"♧  人员  ·  "+store.Data.People.Count(x=>!x.Deleted)+"   ⌄":(label??(project?(store.Data.Projects.Count==0?"暂无项目":"选择项目"):allowClear?"未分配":"选择负责人"))+"  ⌄";
   button.ToolTip=label;
   AutomationProperties.SetName(button,project?"项目下拉管理":manager?"人员下拉管理":"负责人下拉选择");
  }
  void Build(){
   var panel=Ui.Stack();var list=Ui.Stack();var items=project?store.Data.Projects.Select(x=>new Choice{Id=x.Id,Label=x.Name}).ToList():store.Data.People.Where(x=>!x.Deleted).Select(x=>new Choice{Id=x.Id,Label=x.Name}).ToList();
   if(allowClear){var clear=Ui.ButtonAsync("未分配（取消负责人）",owner,()=>PickAsync(""));clear.HorizontalContentAlignment=HorizontalAlignment.Left;clear.BorderThickness=new Thickness(0);clear.Foreground=Ui.Muted;if(String.IsNullOrEmpty(current))clear.Background=Ui.BrandSoft;list.Children.Add(clear);}
   foreach(var item in items)list.Children.Add(BuildRow(item));
   panel.Children.Add(new ScrollViewer{Content=list,MaxHeight=300,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
   if(store.IsRoot){
    var add=Ui.ButtonAsync("＋ 增加"+(project?"项目":"人员"),owner,AddAsync);
    add.Margin=new Thickness(0,8,0,0);add.Foreground=Ui.Brand;panel.Children.Add(add);
   }
   ((Border)popup.Child).Child=panel;
  }
  Grid BuildRow(Choice item){
   var row=new Grid();
   row.ColumnDefinitions.Add(new ColumnDefinition());
   bool hasAccountAction=manager&&!project&&store.IsTeam&&store.IsRoot;
   if(hasAccountAction){
    var label=Ui.Ellipsis(item.Label,13);
    label.Margin=new Thickness(8,0,8,0);
    row.Children.Add(label);
    var account=Ui.ButtonAsync("账号设置",owner,async ()=>{
     popup.IsOpen=false;
     await TeamDialogs.EditAccountAsync(owner,store,item.Id,item.Label);
    });
    account.Padding=new Thickness(8);
    AutomationProperties.SetName(account,item.Label+"的账号设置");
    AddRowAction(row,account);
   }else{
    var pick=Ui.ButtonAsync(item.Label,owner,()=>PickAsync(item.Id));
    pick.HorizontalContentAlignment=HorizontalAlignment.Left;pick.BorderThickness=new Thickness(0);
    if(item.Id==current)pick.Background=Ui.BrandSoft;
    row.Children.Add(pick);
   }
   if(store.IsRoot){
    var delete=Ui.ButtonAsync("×",owner,()=>DeleteAsync(item.Id,item.Label));
    delete.Padding=new Thickness(8);
    delete.BorderThickness=new Thickness(0);
    delete.ToolTip="删除"+item.Label;
    AutomationProperties.SetName(delete,"删除"+item.Label);
    AddRowAction(row,delete);
   }
   return row;
  }
  static void AddRowAction(Grid row,Button button){
   Grid.SetColumn(button,row.ColumnDefinitions.Count);
   row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   row.Children.Add(button);
  }
  async Task PickAsync(string id){
   popup.IsOpen=false;
   if(changed!=null)await changed(id);
   current=id;
   Update();
  }
  async Task AddAsync(){
   if(!store.IsRoot)return;
   popup.IsOpen=false;
   string name=Ui.Prompt(owner,"增加"+(project?"项目":"人员"),project?"项目名称":"人员姓名");
   if(name==null)return;
   string id=Model.Id();
   await store.CommitAsync(d=>{
    if(project){
     if(d.Projects.Any(x=>x.Name==name))throw new InvalidOperationException("项目名称已存在。");
     d.Projects.Add(new Project{Id=id,Name=name});
     d.CurrentProjectId=id;
    }else{
     if(d.People.Any(x=>!x.Deleted&&x.Name==name))throw new InvalidOperationException("人员姓名已存在。");
     d.People.Add(new Person{Id=id,Name=name});
    }
   });
   await PickAsync(id);
  }
  async Task DeleteAsync(string id,string name){
   if(!store.IsRoot)return;
   popup.IsOpen=false;
   string message;
   if(project){
    int count=store.Data.Tasks.Count(t=>t.ProjectId==id);
    message=$"删除项目“{name}”？\n该项目的全部 {count} 项任务、甘特图排期及时间线将一并清除。\n共享人员档案和独立备份文件会保留。允许删除最后一个项目。";
   }else{
    // 人员档案由各项目共享，按整个工作区统计受影响的任务。
    int count=store.Data.Tasks.Count(t=>t.PersonId==id);
    message=$"永久删除人员“{name}”？\n关联任务：{count} 项。";
    if(count>0){
     message+="\n保留任务、计划日期和时间线，负责人改为未分配。执行中的任务退回待执行，未完成的任务退出当前排期。";
    }
    if(store.IsTeam)message+="\n如已设置团队登录账号，账号将一并删除，现有会话将失效。";
   }
   var defaultResult=project?MessageBoxResult.None:MessageBoxResult.Cancel;
   if(MessageBox.Show(owner,message,"删除确认",MessageBoxButton.OKCancel,MessageBoxImage.Warning,defaultResult)!=MessageBoxResult.OK)return;

   // 使用现有保存路径提交任务解绑和人员删除，成功后刷新界面。
   await store.CommitAsync(d=>{
    if(project)Model.DeleteProject(d,id);
    else Model.DeletePerson(d,id);
   });
   await PickAsync(current==id?(project?store.Data.CurrentProjectId:""):current);
  }
 }
}
