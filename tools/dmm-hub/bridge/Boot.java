package com.rikifam.zt300ab.bridge;

import android.content.*;

public final class Boot extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        if (BridgeSettings.configured(context)) {
            try { context.startForegroundService(new Intent(context, Meter.class)); }
            catch (RuntimeException ignored) { /* Open the app once if the OS restricts autostart. */ }
        }
    }
}
