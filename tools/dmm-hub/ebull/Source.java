package com.yscoco.multimeter.ru;

import android.app.*;
import android.os.*;
import android.util.*;
import android.view.*;
import android.widget.*;
import java.io.*;
import java.lang.reflect.Method;
import java.net.*;
import java.util.concurrent.*;

/** Deliver the original eleven-byte packet through e-Bull's own notification handler. */
public final class Source implements Application.ActivityLifecycleCallbacks {
    private static final String MAC = "AA:BB:CC:DD:EE:FF";
    private static final String HOME = "com.yscoco.multimeter.ui.home.HomeActivity";
    private static final String DETAIL = "com.yscoco.multimeter.ui.main.MainActivity";
    private static volatile boolean wifi = true;
    private static volatile long lastLive;
    private final ExecutorService io = Executors.newCachedThreadPool();
    private final Handler main = new Handler(Looper.getMainLooper());
    private Activity current;
    private TextView selector;
    private volatile int generation;
    private Method notifyMeter;

    public static void register(Application app) {
        app.registerActivityLifecycleCallbacks(new Source());
    }

    public static boolean owns(String address) {
        return wifi && MAC.equalsIgnoreCase(address);
    }

    public static boolean online(String address) {
        return owns(address) && lastLive != 0 && SystemClock.elapsedRealtime() - lastLive < 4000;
    }

    private TextView text(String id) {
        int resource = current.getResources().getIdentifier(id, "id", current.getPackageName());
        return current.findViewById(resource);
    }

    private void choose() {
        Activity home = current;
        new AlertDialog.Builder(home).setTitle("Мультиметр ZT-300AB")
            .setItems(new String[]{"Wi-Fi через Xperia", "Bluetooth напрямую"}, (dialog, index) -> {
                boolean next = index == 0;
                if (wifi != next) {
                    wifi = next;
                    lastLive = 0;
                    home.recreate();
                }
            }).show();
    }

    @Override public void onActivityResumed(Activity activity) {
        String name = activity.getClass().getName();
        if (!HOME.equals(name) && !DETAIL.equals(name) && !name.endsWith(".LargeChartActivity")) return;
        current = activity;
        int ticket = ++generation;
        if (HOME.equals(name)) {
            ViewGroup content = activity.findViewById(android.R.id.content);
            selector = content.findViewWithTag("meter.source");
            if (selector == null) {
                selector = new TextView(activity);
                selector.setTag("meter.source");
                int pad = (int)(12*activity.getResources().getDisplayMetrics().density);
                selector.setPadding(pad,pad,pad,pad);
                selector.setTextSize(15);
                selector.setOnClickListener(v -> choose());
                content.addView(selector, new FrameLayout.LayoutParams(-2,-2,Gravity.TOP|Gravity.START));
            }
            selector.setTextColor(0xff6fd9ff);
            selector.setText(wifi ? "Wi-Fi · поиск ▾" : "Bluetooth ▾");
        }
        if (wifi) io.execute(() -> read(ticket));
    }

    private void read(int ticket) {
        if (ticket != generation) return;
        try (Socket socket = new Socket(Proxy.NO_PROXY)) {
            socket.connect(new InetSocketAddress("192.168.1.100",8799),1800);
            socket.setSoTimeout(3500);
            DataInputStream input = new DataInputStream(socket.getInputStream());
            while (ticket == generation) {
                long time = input.readLong();
                byte[] bytes = new byte[11];
                input.readFully(bytes);
                if (ticket != generation) return;
                if (input.available() >= 19) continue;
                main.post(() -> {
                    if (ticket == generation && wifi) apply(time == 0 ? null : bytes,"прибор отключён");
                });
            }
        } catch (IOException offline) { Log.d("DmmWifi", offline.toString()); }
        main.post(() -> {
            if (ticket != generation || !wifi || current == null) return;
            apply(null,"нет связи");
            main.postDelayed(() -> io.execute(() -> read(ticket)),600);
        });
    }

    private void apply(byte[] packet, String state) {
        if (packet != null) {
            try {
                if (notifyMeter == null) notifyMeter = Class.forName("com.yscoco.multimeter.ble.NotifyOrWriteUtil")
                    .getMethod("notify",String.class,byte[].class);
                lastLive = SystemClock.elapsedRealtime();
                notifyMeter.invoke(null, MAC, packet);
                state = "подключён";
            } catch (ReflectiveOperationException error) {
                Log.e("DmmWifi","Обработка показания",error);
                state = "ошибка данных";
                packet = null;
            }
        }
        if (packet == null) {
            lastLive = 0;
            TextView value = text(selector == null ? "count" : "table1");
            if (value != null) value.setText("—");
        }
        if (selector != null) {
            selector.setText("Wi-Fi · " + state + " ▾");
            selector.setTextColor(packet == null ? 0xffffce80 : 0xff6fd9ff);
        } else if (DETAIL.equals(current.getClass().getName())) {
            TextView info = text("info");
            if (info != null) {
                info.setText(packet == null ? "Нет связи" : "Wi-Fi");
                info.setVisibility(View.VISIBLE);
            }
        }
    }

    @Override public void onActivityPaused(Activity activity) {
        if (current == activity) {
            generation++;
            current = null;
            selector = null;
        }
    }
    @Override public void onActivityCreated(Activity a, Bundle b) {}
    @Override public void onActivityStarted(Activity a) {}
    @Override public void onActivityStopped(Activity a) {}
    @Override public void onActivityDestroyed(Activity a) {}
    @Override public void onActivitySaveInstanceState(Activity a, Bundle b) {}
}
