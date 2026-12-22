package com.rikifam.zt300ab.bridge;

import android.content.Context;
import android.util.Log;
import org.json.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.Set;
import java.util.concurrent.*;

final class WebServer {
    private final Context context;
    private final Outbox journal;
    private final Set<Socket> clients=ConcurrentHashMap.newKeySet();
    private final ThreadPoolExecutor workers=new ThreadPoolExecutor(4,16,30,TimeUnit.SECONDS,
        new ArrayBlockingQueue<>(16));
    private volatile boolean closed;
    private volatile ServerSocket listener;
    WebServer(Context c,Outbox j){context=c;journal=j;new Thread(this::listen,"DmmWeb").start();}
    private void listen(){
        while(!closed)try(ServerSocket server=new ServerSocket()){
            listener=server;server.setReuseAddress(true);server.bind(new InetSocketAddress(8798));
            while(!closed){
                Socket socket=server.accept();
                String address=socket.getInetAddress().getHostAddress();
                if(!socket.getInetAddress().isLoopbackAddress()&&!address.startsWith(BridgeSettings.prefix(context))){
                    socket.close();continue;
                }
                socket.setSoTimeout(3500);socket.setTcpNoDelay(true);clients.add(socket);
                try{workers.execute(()->serve(socket));}catch(RejectedExecutionException full){clients.remove(socket);socket.close();}
            }
        }catch(IOException e){if(!closed){Log.w("DmmBridge","Веб-порт недоступен",e);try{Thread.sleep(1500);}catch(InterruptedException stopped){return;}}}
    }
    private void serve(Socket client){
        try(Socket c=client){
            InputStream in=c.getInputStream();
            ByteArrayOutputStream request=new ByteArrayOutputStream();
            int b,state=0;
            while((b=in.read())!=-1&&request.size()<8192){
                request.write(b);
                state=(state==0&&b==13)?1:(state==1&&b==10)?2:(state==2&&b==13)?3:(state==3&&b==10)?4:0;
                if(state==4)break;
            }
            String first=new String(request.toByteArray(),StandardCharsets.US_ASCII).split("\r\n",2)[0];
            String[] parts=first.split(" ");
            if(parts.length!=3||!parts[0].equals("GET")){reply(c,400,"text/plain","Bad request".getBytes(StandardCharsets.UTF_8));return;}
            URI uri=URI.create(parts[1]);
            String path=uri.getPath();
            if("/live".equals(path)){stream(c);return;}
            byte[] data;String mime;
            if("/".equals(path)){
                try(InputStream asset=context.getAssets().open("index.html");
                    ByteArrayOutputStream bytes=new ByteArrayOutputStream()){
                    byte[] buffer=new byte[4096];int count;
                    while((count=asset.read(buffer))!=-1)bytes.write(buffer,0,count);
                    data=bytes.toByteArray();
                }
                mime="text/html";
            }else if("/clock".equals(path)){
                data=Long.toString(System.currentTimeMillis()).getBytes(StandardCharsets.US_ASCII);mime="text/plain";
            }else if("/feed".equals(path)){
                long after=-1,before=0;
                if(uri.getRawQuery()!=null)for(String part:uri.getRawQuery().split("&")){
                    String[] kv=part.split("=",2);if(kv.length!=2)continue;
                    if(kv[0].equals("after"))after=Long.parseLong(kv[1]);
                    if(kv[0].equals("before"))before=Long.parseLong(kv[1]);
                }
                data=journal.feed(after,before).toString().getBytes(StandardCharsets.UTF_8);mime="application/json";
            }else{reply(c,404,"text/plain","Not found".getBytes(StandardCharsets.US_ASCII));return;}
            reply(c,200,mime,data);
        }catch(Exception e){if(!closed)Log.d("DmmWeb",e.toString());}
        finally{clients.remove(client);}
    }
    private void reply(Socket client,int code,String mime,byte[] body)throws IOException{
        OutputStream out=client.getOutputStream();
        out.write(("HTTP/1.1 "+code+" Response\r\nContent-Type: "+mime+"; charset=utf-8\r\n"+
            "Cache-Control: no-store\r\nContent-Length: "+body.length+"\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        out.write(body);out.flush();
    }
    private void stream(Socket client)throws IOException,JSONException{
        OutputStream out=client.getOutputStream();
        out.write(("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        out.flush();
        try(Socket relay=new Socket("127.0.0.1",8799);DataInputStream input=new DataInputStream(relay.getInputStream())){
            relay.setSoTimeout(3500);
            while(!closed){
                long at=input.readLong();byte[] raw=new byte[11];input.readFully(raw);
                JSONObject data=new JSONObject();JSONObject last=new JSONObject();
                last.put("at",at);last.put("raw",at==0?JSONObject.NULL:android.util.Base64.encodeToString(raw,android.util.Base64.NO_WRAP));
                data.put("online",at!=0);data.put("seen",at);data.put("latest",last);
                out.write(("data: "+data+"\n\n").getBytes(StandardCharsets.UTF_8));out.flush();
            }
        }
    }
    void close(){
        closed=true;
        try{if(listener!=null)listener.close();}catch(IOException ignored){}
        for(Socket c:clients)try{c.close();}catch(IOException ignored){}
        workers.shutdownNow();
    }
}
