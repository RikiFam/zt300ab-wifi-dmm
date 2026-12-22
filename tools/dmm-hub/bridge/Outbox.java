package com.rikifam.zt300ab.bridge;

import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.util.Base64;
import org.json.*;
import java.util.*;
import java.util.concurrent.*;

/** Native journal. Live delivery always precedes asynchronous SQLite work. */
final class Outbox {
    private final SQLiteDatabase db;
    private final ExecutorService worker=Executors.newSingleThreadExecutor();
    private volatile long seen;
    private volatile byte[] latest;
    private final String journalId;
    Outbox(Context context) {
        String identity=BridgeSettings.prefs(context).getString("journal",null);
        if(identity==null){
            identity=UUID.randomUUID().toString();
            BridgeSettings.prefs(context).edit().putString("journal",identity).commit();
        }
        journalId=identity;
        db=context.openOrCreateDatabase("meter.db",0,null);
        db.enableWriteAheadLogging();
        db.execSQL("CREATE TABLE IF NOT EXISTS events(id INTEGER PRIMARY KEY AUTOINCREMENT,session TEXT,at INTEGER,elapsed INTEGER,raw BLOB)");
    }
    void add(String session,long at,long elapsed,byte[] raw) {
        byte[] frame=raw==null?null:raw.clone();
        seen=at;latest=frame;
        worker.execute(()->{
            // The producer suppresses most unchanged packets. Compare the database
            // tail too, so reconnect retries and keep-alives cannot create copies.
            try(Cursor c=db.rawQuery("SELECT session,raw FROM events ORDER BY id DESC LIMIT 1",null)){
                if(c.moveToFirst()&&session.equals(c.getString(0))&&Arrays.equals(c.getBlob(1),frame))return;
            }
            db.execSQL("INSERT INTO events(session,at,elapsed,raw) VALUES(?,?,?,?)",new Object[]{session,at,elapsed,frame});
        });
    }
    private JSONObject row(Cursor c)throws JSONException {
        JSONObject o=new JSONObject();
        o.put("id",c.getLong(0));o.put("session",c.getString(1));o.put("at",c.getLong(2));o.put("elapsed",c.getLong(3));
        o.put("raw",c.isNull(4)?JSONObject.NULL:Base64.encodeToString(c.getBlob(4),Base64.NO_WRAP));
        return o;
    }
    JSONObject feed(long after,long before)throws JSONException {
        ArrayList<JSONObject> rows=new ArrayList<>();
        String query=after>=0?"SELECT * FROM events WHERE id>? ORDER BY id LIMIT 250":
            "SELECT * FROM events WHERE id<? ORDER BY id DESC LIMIT 80";
        long cursor=after>=0?after:before>0?before:Long.MAX_VALUE;
        try(Cursor c=db.rawQuery(query,new String[]{Long.toString(cursor)})){while(c.moveToNext())rows.add(row(c));}
        if(after<0)Collections.reverse(rows);
        JSONObject last=null;
        try(Cursor c=db.rawQuery("SELECT * FROM events ORDER BY id DESC LIMIT 1",null)){if(c.moveToFirst())last=row(c);}
        boolean online=latest!=null&&Math.abs(System.currentTimeMillis()-seen)<6500;
        JSONObject result=new JSONObject();
        result.put("online",online);result.put("seen",seen);
        result.put("journal",journalId);
        result.put("latest",last==null?JSONObject.NULL:last);result.put("events",new JSONArray(rows));
        return result;
    }
    void close(){worker.execute(db::close);worker.shutdown();}
}
