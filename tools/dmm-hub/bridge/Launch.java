package com.rikifam.zt300ab.bridge;

import android.Manifest;
import android.app.*;
import android.bluetooth.*;
import android.bluetooth.le.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.os.*;
import android.widget.*;
import java.util.*;

public final class Launch extends Activity {
    private EditText meter, subnet;
    private LinearLayout results;
    private TextView status;
    private BluetoothLeScanner scanner;
    private final Handler timer=new Handler(Looper.getMainLooper());
    private final Set<String> found=new HashSet<>();
    private boolean showAll;
    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        setTitle("Мультиметр · мост");
        int pad=(int)(18*getResources().getDisplayMetrics().density);
        ScrollView scroll=new ScrollView(this);
        LinearLayout body=new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(pad,pad,pad,pad);
        scroll.addView(body);setContentView(scroll);
        label(body,"ZT-300AB — Bluetooth → Wi-Fi",22);
        label(body,"Выбери свой мультиметр. На остальных устройствах открой ссылку этого телефона.",15);
        label(body,"MAC мультиметра",15);
        meter=new EditText(this);meter.setSingleLine(true);meter.setHint("AA:BB:CC:DD:EE:FF");
        meter.setText(BridgeSettings.address(this));body.addView(meter);
        button(body,"Найти мультиметр",v->scan(false));
        button(body,"Показать все BLE-устройства",v->scan(true));
        results=new LinearLayout(this);results.setOrientation(LinearLayout.VERTICAL);body.addView(results);
        label(body,"Домашняя подсеть /24",15);
        subnet=new EditText(this);subnet.setSingleLine(true);subnet.setHint("Первые три октета и точка");
        subnet.setText(BridgeSettings.prefs(this).getString("prefix",BridgeSettings.suggestedPrefix()));
        body.addView(subnet);
        button(body,"Сохранить и запустить",v->start());
        button(body,"Остановить мост",v->{
            BridgeSettings.prefs(this).edit().putBoolean("enabled",false).apply();
            stopService(new Intent(this,Meter.class));status.setText("Мост остановлен");
        });
        String ip=BridgeSettings.localAddress();
        label(body,"Ссылка для телефонов и компьютеров",15);
        TextView link=label(body,ip.isEmpty()?"Подключи телефон к домашнему Wi-Fi":"http://"+ip+":8798/",19);
        link.setTextIsSelectable(true);
        label(body,"В Windows укажи этот IP в меню «Wi-Fi через Xperia». История хранится на этом телефоне. Для постоянной работы разреши уведомления и фоновую работу приложения в настройках батареи.",15);
        status=label(body,BridgeSettings.configured(this)?"Мост настроен":"Сначала выбери мультиметр",16);
    }
    private TextView label(LinearLayout parent,String text,int size) {
        TextView view=new TextView(this);view.setText(text);view.setTextSize(size);view.setPadding(0,12,0,10);parent.addView(view);return view;
    }
    private void button(LinearLayout parent,String text,android.view.View.OnClickListener action) {
        Button b=new Button(this);b.setText(text);b.setOnClickListener(action);parent.addView(b);
    }
    private boolean permissions() {
        if (checkSelfPermission(Manifest.permission.BLUETOOTH_SCAN)!=PackageManager.PERMISSION_GRANTED ||
            checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT)!=PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.BLUETOOTH_SCAN,Manifest.permission.BLUETOOTH_CONNECT},10);
            status.setText("Разреши доступ к ближайшим устройствам и нажми кнопку ещё раз");return false;
        }
        return true;
    }
    private void start() {
        if(!permissions())return;
        String mac=meter.getText().toString().trim().toUpperCase(Locale.ROOT);
        String prefix=subnet.getText().toString().trim();
        if(!BluetoothAdapter.checkBluetoothAddress(mac) || mac.equals("AA:BB:CC:DD:EE:FF")) {
            meter.setError("Выбери настоящий MAC мультиметра");return;
        }
        if(!BridgeSettings.validPrefix(prefix)) {subnet.setError("Например 192.168.1. — только домашняя подсеть");return;}
        stopScan();
        stopService(new Intent(this,Meter.class));
        BridgeSettings.prefs(this).edit().putString("meter",mac).putString("prefix",prefix).putBoolean("enabled",true).apply();
        try {startForegroundService(new Intent(this,Meter.class));status.setText("Мост запущен. Включи Bluetooth мультиметра.");}
        catch(RuntimeException e) {status.setText("Запуск не удался. "+e.getMessage());}
        if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},11);
    }
    private void scan(boolean all) {
        if(!permissions())return;
        stopScan();showAll=all;
        BluetoothManager manager=getSystemService(BluetoothManager.class);
        BluetoothAdapter adapter=manager==null?null:manager.getAdapter();
        if(adapter==null||!adapter.isEnabled()){status.setText("Включи Bluetooth телефона");return;}
        scanner=adapter.getBluetoothLeScanner();
        found.clear();results.removeAllViews();
        status.setText("Поиск 12 секунд. Включи Bluetooth мультиметра.");
        scanner.startScan(null,new ScanSettings.Builder().setScanMode(ScanSettings.SCAN_MODE_LOW_LATENCY).build(),callback);
        timer.postDelayed(()->{stopScan();status.setText(found.isEmpty()?"Устройства не найдены. Проверь Bluetooth прибора или введи MAC.":"Выбери мультиметр из списка");},12000);
    }
    private final ScanCallback callback=new ScanCallback(){
        @Override public void onScanResult(int type,ScanResult result) {
            String name=result.getDevice().getName();
            String title=name==null?"BLE-устройство":name;
            String address=result.getDevice().getAddress();
            String lower=title.toLowerCase(Locale.ROOT);
            boolean compatible=lower.contains("dmm")||lower.contains("zt-")||lower.contains("zoyi")||lower.contains("zotek");
            if(!showAll&&!compatible)return;
            runOnUiThread(()->{
                if(scanner==null||!found.add(address))return;
                button(results,title+"\n"+address,v->{meter.setText(address);stopScan();status.setText("Выбран "+title);});
            });
        }
        @Override public void onScanFailed(int code){runOnUiThread(()->{stopScan();status.setText("Ошибка поиска "+code);});}
    };
    private void stopScan(){
        timer.removeCallbacksAndMessages(null);
        if(scanner!=null){try{scanner.stopScan(callback);}catch(RuntimeException ignored){}scanner=null;}
    }
    @Override public void onPause(){stopScan();super.onPause();}
}
