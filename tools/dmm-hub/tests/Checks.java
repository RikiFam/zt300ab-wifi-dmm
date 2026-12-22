package com.rikifam.zt300ab.bridge;

import android.app.Instrumentation;
import android.content.Context;
import android.os.Bundle;
import java.net.*;
import java.io.*;
import java.util.concurrent.*;
import org.json.*;

public final class Checks extends Instrumentation {
    @Override public void onCreate(Bundle b){super.onCreate(b);start();}
    private static void check(boolean value,String name){if(!value)throw new AssertionError(name);}
    private static ExecutorService worker(Outbox journal)throws Exception {
        java.lang.reflect.Field f=Outbox.class.getDeclaredField("worker");f.setAccessible(true);
        return (ExecutorService)f.get(journal);
    }
    private static void idle(Outbox j)throws Exception{worker(j).submit(()->{}).get(5,TimeUnit.SECONDS);}
    private static String get(String path)throws Exception{
        HttpURLConnection c=(HttpURLConnection)new URL("http://127.0.0.1:8798"+path).openConnection();
        c.setConnectTimeout(2000);c.setReadTimeout(2000);
        try(InputStream in=c.getInputStream();ByteArrayOutputStream bytes=new ByteArrayOutputStream()){
            byte[] b=new byte[4096];int n;while((n=in.read(b))!=-1)bytes.write(b,0,n);
            return bytes.toString("UTF-8");
        }finally{c.disconnect();}
    }
    @Override public void onStart(){
        Bundle result=new Bundle();
        try{
            Context c=getTargetContext();
            c.deleteDatabase("meter.db");
            Outbox journal=new Outbox(c);
            byte[] a=new byte[11],b=new byte[11];b[0]=1;
            String session="00000000-0000-0000-0000-000000000001";
            journal.add(session,1000,0,a);journal.add(session,1001,1,a);
            journal.add(session,1001,1,b);journal.add(session,1001,1,a);journal.add(session,1002,2,null);
            idle(journal);
            JSONObject feed=journal.feed(0,0);
            check(feed.getJSONArray("events").length()==4,"duplicate suppression preserves A/B/A");
            check(feed.getJSONArray("events").getJSONObject(3).isNull("raw"),"disconnect");
            String identity=feed.getString("journal");
            journal.close();worker(journal).awaitTermination(5,TimeUnit.SECONDS);
            journal=new Outbox(c);
            check(journal.feed(0,0).getJSONArray("events").length()==4,"restart keeps rows");
            check(identity.equals(journal.feed(0,0).getString("journal")),"restart keeps identity");
            for(int i=0;i<253;i++){byte[] raw=new byte[11];raw[0]=(byte)i;journal.add(session,2000+i,i,raw);}
            idle(journal);
            check(journal.feed(0,0).getJSONArray("events").length()==250,"page bound");
            check(journal.feed(250,0).getJSONArray("events").length()==7,"catch-up");
            Relay relay=new Relay(c);
            WebServer web=new WebServer(c,journal);
            Thread.sleep(250);
            check(get("/").contains("ZT-300AB"),"packaged web page");
            check(new JSONObject(get("/feed?after=250")).getJSONArray("events").length()==7,"HTTP feed");
            check(Long.parseLong(get("/clock"))>0,"HTTP clock");
            try(Socket one=new Socket("127.0.0.1",8799);Socket two=new Socket("127.0.0.1",8799)){
                one.setSoTimeout(2000);two.setSoTimeout(2000);Thread.sleep(150);
                DataInputStream first=new DataInputStream(one.getInputStream()),second=new DataInputStream(two.getInputStream());
                for(int i=1;i<=8;i++){
                    relay.publish(3000+i,a);
                    check(first.readLong()==3000+i&&second.readLong()==3000+i,"live packet order");
                    byte[] x=new byte[11],y=new byte[11];first.readFully(x);second.readFully(y);
                    check(java.util.Arrays.equals(x,y),"live packet bytes");
                }
            }
            web.close();relay.close();journal.close();worker(journal).awaitTermination(5,TimeUnit.SECONDS);
            c.deleteDatabase("meter.db");
            result.putString("stream","Native journal, restart, HTTP, pagination and two live clients passed");
            finish(0,result);
        }catch(Throwable failure){result.putString("stream",failure.toString());finish(1,result);}
    }
}
