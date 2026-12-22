package com.sog03.dmm;

import android.app.*;
import android.bluetooth.*;
import android.bluetooth.le.*;
import android.content.Intent;
import android.net.wifi.WifiManager;
import android.os.*;
import android.util.Log;
import java.util.*;

public final class Meter extends Service {
    private static final String ADDRESS = "AA:BB:CC:DD:EE:FF";
    private static final UUID SERVICE = UUID.fromString("0000fff0-0000-1000-8000-00805f9b34fb");
    private static final UUID DATA = UUID.fromString("0000fff4-0000-1000-8000-00805f9b34fb");
    private static final UUID CCC = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb");
    private final Handler main = new Handler(Looper.getMainLooper());
    private BluetoothLeScanner scanner;
    private volatile BluetoothGatt link;
    private Relay relay;
    private boolean running;
    private Outbox outbox;
    private String session;
    private long started, deadline, sent;
    private byte[] last;
    private PowerManager.WakeLock cpu;
    private WifiManager.WifiLock radio;

    private void status(String text) {
        Log.i("DmmBridge", text);
        startForeground(17, new Notification.Builder(this, "meter")
            .setContentTitle("Мультиметр ZT-300AB").setContentText(text)
            .setSmallIcon(android.R.drawable.stat_sys_data_bluetooth)
            .setOnlyAlertOnce(true).setOngoing(true).build());
    }

    @Override public void onCreate() {
        getSystemService(NotificationManager.class).createNotificationChannel(
            new NotificationChannel("meter", "Мультиметр", NotificationManager.IMPORTANCE_LOW));
        status("Ожидание мультиметра");
        outbox = new Outbox(this);
        relay = new Relay();
        cpu = getSystemService(PowerManager.class).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "Dmm:receive");
        radio = getApplicationContext().getSystemService(WifiManager.class)
            .createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "Dmm:stream");
        running = true;
        tick();
    }

    @Override public int onStartCommand(Intent intent, int flags, int id) { return START_STICKY; }
    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public void onDestroy() {
        running = false;
        main.removeCallbacksAndMessages(null);
        reset();
        relay.close();
        outbox.close();
    }

    private void reset() {
        if (cpu.isHeld()) cpu.release();
        if (radio.isHeld()) radio.release();
        if (scanner != null) {
            scanner.stopScan(scan);
            scanner = null;
        }
        if (link != null) {
            link.close();
            link = null;
        }
        if (last != null) {
            relay.publish(0,null);
            outbox.add(session, System.currentTimeMillis(), SystemClock.elapsedRealtime() - started, null);
            last = null;
        }
        if (running) status("Ожидание мультиметра");
    }

    private void tick() {
        long now = SystemClock.elapsedRealtime();
        if (now >= deadline && (link != null || scanner != null)) reset();
        BluetoothAdapter adapter = getSystemService(BluetoothManager.class).getAdapter();
        if (scanner == null && link == null && adapter.isEnabled()) {
            scanner = adapter.getBluetoothLeScanner();
            if (scanner != null) {
                deadline = now + 120000;
                scanner.startScan(Collections.singletonList(new ScanFilter.Builder().setDeviceAddress(ADDRESS).build()),
                    new ScanSettings.Builder().setScanMode(ScanSettings.SCAN_MODE_BALANCED).build(), scan);
            }
        }
        main.postDelayed(this::tick, 2000);
    }

    private final ScanCallback scan = new ScanCallback() {
        @Override public void onScanFailed(int code) {
            Log.w("DmmBridge", "scan " + code);
            scanner = null;
        }

        @Override public void onScanResult(int type, ScanResult result) {
            if (!running || scanner == null || !ADDRESS.equals(result.getDevice().getAddress())) return;
            scanner.stopScan(this);
            scanner = null;
            status("Подключение по Bluetooth");
            session = UUID.randomUUID().toString();
            started = SystemClock.elapsedRealtime();
            deadline = started + 35000;
            link = result.getDevice().connectGatt(Meter.this, false, callbacks, BluetoothDevice.TRANSPORT_LE);
        }
    };

    private final BluetoothGattCallback callbacks = new BluetoothGattCallback() {
        @Override public void onConnectionStateChange(BluetoothGatt gatt, int code, int state) {
            main.post(() -> {
                if (gatt != link) return;
                if (code != 0 || state == BluetoothProfile.STATE_DISCONNECTED) reset();
                else if (state == BluetoothProfile.STATE_CONNECTED) {
                    if (!cpu.isHeld()) cpu.acquire();
                    if (!radio.isHeld()) radio.acquire();
                    deadline = SystemClock.elapsedRealtime() + 45000;
                    if (!gatt.discoverServices()) reset();
                }
            });
        }

        @Override public void onServicesDiscovered(BluetoothGatt gatt, int code) {
            main.post(() -> {
                if (gatt != link) return;
                BluetoothGattService service = gatt.getService(SERVICE);
                BluetoothGattCharacteristic data = service == null ? null : service.getCharacteristic(DATA);
                BluetoothGattDescriptor descriptor = data == null ? null : data.getDescriptor(CCC);
                if (code != 0 || descriptor == null || !gatt.setCharacteristicNotification(data, true) ||
                    gatt.writeDescriptor(descriptor, BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE) != 0) reset();
            });
        }

        @Override public void onDescriptorWrite(BluetoothGatt gatt, BluetoothGattDescriptor desc, int code) {
            main.post(() -> {
                if (link != gatt) return;
                if (code != 0) reset();
                else gatt.requestConnectionPriority(BluetoothGatt.CONNECTION_PRIORITY_HIGH);
            });
        }

        @Override public void onCharacteristicChanged(BluetoothGatt gatt, BluetoothGattCharacteristic data, byte[] bytes) {
            if (link != gatt || !DATA.equals(data.getUuid()) || bytes.length != 11) return;
            long at = System.currentTimeMillis();
            relay.publish(at, bytes);
            long now = SystemClock.elapsedRealtime();
            main.post(() -> {
                if (link != gatt || !DATA.equals(data.getUuid())) return;
                deadline = now + 12000;
                if (last == null) {
                    status("Показания поступают");
                    Log.i("DmmBridge", "Frame size " + bytes.length);
                }
                if (Arrays.equals(last, bytes) && now - sent < 1500) return;
                outbox.add(session, at, now - started, bytes);
                last = bytes;
                sent = now;
            });
        }
    };
}
