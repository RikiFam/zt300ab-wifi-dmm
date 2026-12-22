package com.sog03.dmmviewer;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;

public final class Launch extends Activity {
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        Intent meter = new Intent().setClassName("com.yscoco.multimeter.ru","com.yscoco.multimeter.ui.SplashActivity");
        try { startActivity(meter); }
        catch (android.content.ActivityNotFoundException missing) {
            startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse("http://192.168.1.100:8798/")));
        }
        finish();
    }
}
