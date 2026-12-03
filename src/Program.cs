// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 老秦进度管理软件贡献者

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Reflection;
using System.Runtime.Versioning;

[assembly:AssemblyTitle("老秦进度管理软件")]
[assembly:AssemblyDescription("项目、任务时间线与人员甘特图")]
[assembly:SupportedOSPlatform("windows")]
[assembly:AssemblyProduct("老秦进度管理软件")]
[assembly:AssemblyCompany("老秦")]
[assembly:AssemblyCopyright("Copyright 2026 老秦进度管理软件贡献者")]
[assembly:AssemblyVersion("1.1.4.0")]
[assembly:AssemblyFileVersion("1.1.4.0")]

namespace LaoQin.ProgressManager {
 public static class Program {
  [STAThread] public static int Main(string[] args){
   Thread.CurrentThread.CurrentCulture=CultureInfo.GetCultureInfo("zh-CN");Thread.CurrentThread.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");
   string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LaoQinProgress");
   for(int i=0;i<args.Length-1;i++)if(args[i]=="--data-dir")directory=Path.GetFullPath(args[i+1]);
   try{
    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Ui.Init();
    if(args.Length>1&&args[0]=="--self-test"){Tests.Run(Path.GetFullPath(args[1]));return 0;}
    if(args.Length>1&&args[0]=="--ui-check"){
     app.ShutdownMode=ShutdownMode.OnMainWindowClose;
     return VisualTests.Run(app,Path.GetFullPath(args[1]));
    }
    app.DispatcherUnhandledException+=(s,e)=>{
     Trace.TraceError("界面操作未完成：{0}",e.Exception.GetType().Name);
     MessageBox.Show("操作未完成。\n"+e.Exception.Message,"老秦",MessageBoxButton.OK,MessageBoxImage.Error);
     e.Handled=true;
    };
    app.Startup+=(s,e)=>ShowWorkspace();
    return app.Run();

    void ShowWorkspace(){
     var store=TeamDialogs.SignIn(directory);
     if(store==null){app.Shutdown();return;}

     MainWindow window;
     try{window=new MainWindow(store);}
     catch{store.Dispose();throw;}
     window.Closed+=(s,e)=>store.Dispose();
     window.SignedOut+=()=>{
      // 退出登录先关闭当前工作区，再打开新的登录窗口。
      app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
      window.Close();
      app.Dispatcher.BeginInvoke(new Action(ShowWorkspace));
     };
     app.MainWindow=window;
     app.ShutdownMode=ShutdownMode.OnMainWindowClose;
     window.Show();
    }
   }catch(Exception e){
    if(args.Length>1&&(args[0]=="--self-test"||args[0]=="--ui-check")){Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"FAILED.txt"),e.ToString());return 1;}
    MessageBox.Show(e.Message,"老秦进度管理软件启动失败",MessageBoxButton.OK,MessageBoxImage.Error);return 1;
   }
  }
 }
}
