package com.terminallink.remote;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RectF;
import android.view.GestureDetector;
import android.view.MotionEvent;
import android.view.ScaleGestureDetector;
import android.view.View;

// Local viewport only. No reference to the transport or terminal input path.
final class ScreenViewImage extends View {
 private final Paint paint=new Paint(Paint.FILTER_BITMAP_FLAG);
 private final RectF destination=new RectF();
 private final ScaleGestureDetector pinch;
 private final GestureDetector touch;
 private Bitmap frame;
 private float zoom=1,dx,dy;

 ScreenViewImage(Context context){
  super(context);
  setBackgroundColor(0xff070c13);
  pinch=new ScaleGestureDetector(context,new ScaleGestureDetector.SimpleOnScaleGestureListener(){
   @Override public boolean onScale(ScaleGestureDetector g){
    float previous=zoom;
    zoom=Math.min(6,Math.max(1,zoom*g.getScaleFactor()));
    float x=g.getFocusX()-getWidth()/2f,y=g.getFocusY()-getHeight()/2f;
    dx=x+(dx-x)*zoom/previous;dy=y+(dy-y)*zoom/previous;
    position();
    return true;
   }
  });
  pinch.setQuickScaleEnabled(false);
  touch=new GestureDetector(context,new GestureDetector.SimpleOnGestureListener(){
   @Override public boolean onDown(MotionEvent e){return true;}
   @Override public boolean onDoubleTap(MotionEvent e){return performClick();}
   @Override public boolean onScroll(MotionEvent a,MotionEvent b,float x,float y){
    if(!pinch.isInProgress()){dx-=x;dy-=y;position();}
    return true;
   }
  });
 }
 @Override public boolean performClick(){super.performClick();fit();return true;}
 @Override public boolean onTouchEvent(MotionEvent e){pinch.onTouchEvent(e);touch.onTouchEvent(e);return true;}
 @Override protected void onSizeChanged(int w,int h,int oldW,int oldH){fit();}
 private void fit(){zoom=1;dx=dy=0;position();}
 private void position(){
  if(frame!=null){
   float w=getWidth(),h=getHeight();
   float scale=Math.min(w/frame.getWidth(),h/frame.getHeight())*zoom;
   float fw=frame.getWidth()*scale,fh=frame.getHeight()*scale;
   float maxX=Math.max(0,(fw-w)/2),maxY=Math.max(0,(fh-h)/2);
   dx=Math.max(-maxX,Math.min(maxX,dx));dy=Math.max(-maxY,Math.min(maxY,dy));
   float left=(w-fw)/2+dx,top=(h-fh)/2+dy;
   destination.set(left,top,left+fw,top+fh);
  }
  invalidate();
 }
 void clear(){frame=null;fit();}
 void display(Bitmap next){
  // Server may reduce JPEG dimensions for a noisy frame. Keep the user's
  // zoom and pan when only the wire resolution changes.
  boolean resized=frame==null||Math.abs((float)frame.getWidth()/frame.getHeight()-(float)next.getWidth()/next.getHeight())>.01f;
  frame=next;
  if(resized)fit();else position();
 }
 @Override protected void onDraw(Canvas canvas){
  super.onDraw(canvas);
  if(frame!=null)canvas.drawBitmap(frame,null,destination,paint);
 }
}
