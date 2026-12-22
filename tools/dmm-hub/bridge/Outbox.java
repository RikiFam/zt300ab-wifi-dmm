package com.sog03.dmm;

import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.util.Base64;
import android.util.Log;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

final class Outbox {
    private final SQLiteDatabase db;
    private final ScheduledExecutorService worker = Executors.newSingleThreadScheduledExecutor();
    private final AtomicBoolean pending = new AtomicBoolean();

    Outbox(Context context) {
        db = context.openOrCreateDatabase("outbox.db", 0, null);
        db.execSQL("CREATE TABLE IF NOT EXISTS queue(id INTEGER PRIMARY KEY AUTOINCREMENT, payload TEXT)");
        send();
    }

    void add(String session, long at, long elapsed, byte[] raw) {
        String frame = raw == null ? "" : Base64.encodeToString(raw, Base64.NO_WRAP);
        String payload = session + "," + at + "," + elapsed + "," + frame;
        db.execSQL("INSERT INTO queue(payload) VALUES (?)", new Object[]{payload});
        send();
    }

    private void send() {
        if (pending.compareAndSet(false,true)) worker.execute(this::flush);
    }

    private void flush() {
        int retry = 0;
        try {
            for (int batch = 0; batch < 32; batch++) {
                long id;
                String payload;
                try (Cursor cursor = db.rawQuery("SELECT id,payload FROM queue ORDER BY id LIMIT 1", null)) {
                    if (!cursor.moveToFirst()) return;
                    id = cursor.getLong(0);
                    payload = cursor.getString(1);
                }
                HttpURLConnection http = (HttpURLConnection) new URL("http://127.0.0.1:8798/frame").openConnection(Proxy.NO_PROXY);
                try {
                    http.setInstanceFollowRedirects(false);
                    http.setDoOutput(true);
                    http.setConnectTimeout(1500);
                    http.setReadTimeout(3000);
                    http.setRequestProperty("Content-Type", "application/octet-stream");
                    try (OutputStream body = http.getOutputStream()) {
                        body.write((id + "," + payload).getBytes(StandardCharsets.US_ASCII));
                    }
                    if (http.getResponseCode() != 204) throw new IOException("HTTP " + http.getResponseCode());
                } finally {
                    http.disconnect();
                }
                db.delete("queue", "id=?", new String[]{Long.toString(id)});
            }
        } catch (Exception ex) {
            Log.w("DmmBridge", "Очередь сохранена: " + ex.getMessage());
            retry = 1000;
        } finally {
            pending.set(false);
            if (!worker.isShutdown()) {
                try (Cursor cursor = db.rawQuery("SELECT 1 FROM queue LIMIT 1",null)) {
                    if (cursor.moveToFirst() && pending.compareAndSet(false,true))
                        worker.schedule(this::flush,retry,TimeUnit.MILLISECONDS);
                }
            }
        }
    }

    void close() {
        worker.execute(db::close);
        worker.shutdown();
    }
}
