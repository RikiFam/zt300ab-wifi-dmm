package com.sog03.dmm;

import android.content.*;

public final class Boot extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        context.startForegroundService(new Intent(context, Meter.class));
    }
}
