package com.sog03.dmm;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;

public final class Launch extends Activity {
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        startForegroundService(new Intent(this, Meter.class));
        finish();
    }
}
