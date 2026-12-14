package com.terminallink.remote;

import android.app.AlertDialog;
import android.content.DialogInterface;
import android.content.res.ColorStateList;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.InsetDrawable;
import android.graphics.drawable.RippleDrawable;
import android.view.View;
import android.widget.Button;

final class TransferViews {
 private static final int SURFACE=0xff19283a,ACCENT=0xff8bdad3,DANGER=0xffffaaa4;

 static GradientDrawable surface(MainActivity activity,int radius){
  GradientDrawable shape=new GradientDrawable();
  shape.setColor(SURFACE);
  shape.setCornerRadius(activity.dp(radius));
  return shape;
 }

 // Match the visible control, not its transparent touch padding. Large text
 // and touch exploration keep the platform's more spacious menu rows.
 static final int SELECTOR_INSET=6;
 static boolean compactMenu(MainActivity activity){
  android.view.accessibility.AccessibilityManager access=activity.getSystemService(android.view.accessibility.AccessibilityManager.class);
  return useCompactRows(activity.getResources().getConfiguration().fontScale,access!=null&&access.isTouchExplorationEnabled());
 }
 static boolean useCompactRows(float fontScale,boolean touchExploration){
  return fontScale<=1.3f&&!touchExploration;
 }
 static int tabRowHeight(MainActivity activity){
  return activity.dp(48)-(compactMenu(activity)?2*activity.dp(SELECTOR_INSET):0);
 }
 static android.widget.PopupMenu toolbarMenu(MainActivity activity,View anchor,int gravity){
  android.content.Context context=compactMenu(activity)?new android.view.ContextThemeWrapper(activity,R.style.ToolbarMenu):activity;
  return new android.widget.PopupMenu(context,anchor,gravity);
 }

 // A 32 dp surface lives inside the 48 dp button, including ripple and focus.
 static void toolbar(Button action,int color){
  action.setTextSize(12);action.setSingleLine(true);
  action.setMinWidth((int)(48*action.getResources().getDisplayMetrics().density+.5f));
  round(action,color,7,8);
 }
 static void round(Button action,int color,int radius){round(action,color,radius,2);}
 private static void round(Button action,int color,int radius,int verticalInset){
  float density=action.getResources().getDisplayMetrics().density;
  GradientDrawable shape=new GradientDrawable();
  shape.setCornerRadius(radius*density);
  shape.setColor(new ColorStateList(new int[][]{
   {-android.R.attr.state_enabled},{android.R.attr.state_selected},{}},
   new int[]{0xff1c2939,0xff275854,color}));
  int gap=Math.round(2*density);
  action.setStateListAnimator(null);
  action.setElevation(0);
  action.setBackgroundTintList(null);
  action.setBackground(new InsetDrawable(new RippleDrawable(ColorStateList.valueOf(0x40d4fff9),shape,null),gap,Math.round(verticalInset*density),gap,Math.round(verticalInset*density)));
 }

 static void primary(Button action){
  round(action,0xff79ded1,22);
  action.setTextColor(new ColorStateList(new int[][]{{-android.R.attr.state_enabled},{}},new int[]{0xff94a7bf,0xff102126}));
 }

 static AlertDialog show(MainActivity activity,AlertDialog.Builder builder,boolean destructive){
  AlertDialog dialog=builder.show();
  style(activity,dialog,destructive);
  return dialog;
 }

 static void style(MainActivity activity,AlertDialog dialog,boolean destructive){
  if(dialog.getWindow()!=null)dialog.getWindow().setBackgroundDrawable(new InsetDrawable(surface(activity,18),activity.dp(8)));
  for(int id:new int[]{DialogInterface.BUTTON_NEGATIVE,DialogInterface.BUTTON_NEUTRAL,DialogInterface.BUTTON_POSITIVE}){
   Button button=dialog.getButton(id);if(button==null)continue;
   round(button,0xff23374c,16);
   button.setTextColor(id==DialogInterface.BUTTON_POSITIVE&&destructive?DANGER:ACCENT);
   button.setPadding(activity.dp(12),0,activity.dp(12),0);
   button.setMinHeight(activity.dp(48));
  }
 }

 static void describe(View view,String label){view.setContentDescription(label);view.setTooltipText(label);}
}
