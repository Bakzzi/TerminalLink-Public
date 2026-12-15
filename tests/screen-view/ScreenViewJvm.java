package com.terminallink.remote;

final class ScreenViewJvm {
 static void check(boolean condition,String name){if(!condition)throw new AssertionError(name);}
 public static void main(String[] args){
  ScreenViewRequests view=new ScreenViewRequests();
  String list=view.begin();
  check(view.waiting(list)&&view.begin().isEmpty()&&!view.frame(list,""),"one request, no automatic frame");
  check(view.finish(list)&&!view.finish(list),"ignore duplicate");
  view.select("a");
  String frame=view.begin();
  check(view.frame(frame,"a")&&!view.frame(frame,"b")&&!view.frame(list,"a"),"id and source");
  view.select("b");
  String replacement=view.begin();
  check(!view.finish(frame)&&view.frame(replacement,"b"),"discard late decode");
  view.select("");
  check(!view.finish(replacement),"clear on error");
  String last=view.begin();
  view.close();
  check(!view.waiting(last)&&view.begin().isEmpty(),"no sends or display after dismiss");
  ScreenViewRequests reopened=new ScreenViewRequests();
  String fresh=reopened.begin();
  check(!fresh.equals(last)&&!reopened.waiting(last),"new dialog ignores previous response");
  check(ScreenViewRequests.bounded(1600,900,524288)&&!ScreenViewRequests.bounded(0,1,1)
   &&!ScreenViewRequests.bounded(1601,900,2)&&!ScreenViewRequests.bounded(1,1601,2)
   &&!ScreenViewRequests.bounded(1,1,524289),"decoder bounds");
  System.out.println("PASS screen request correlation, old decoder results, dismissal, size limits");
 }
}
