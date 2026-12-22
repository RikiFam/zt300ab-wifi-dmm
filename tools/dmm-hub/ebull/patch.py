"""Patch e-Bull RU 1.0.12's UI transport only. Keep the original BLE decoder."""
import sys
from pathlib import Path

root = Path(sys.argv[1]) / "smali/com/yscoco/multimeter"
source = "Lcom/yscoco/multimeter/ru/Source;"


def insert(path, marker, extra):
    file = root / (path + ".smali")
    text = file.read_text(encoding="utf-8")
    if text.count(marker) != 1:
        raise ValueError(f"Unexpected version of {path}: {marker}")
    file.write_text(text.replace(marker, marker + "\n" + extra), encoding="utf-8")


insert("MultimeterApp", "invoke-super {p0}, Lcom/yscoco/blue/app/BaseBlueApplication;->onCreate()V",
       f"    invoke-static {{p0}}, {source}->register(Landroid/app/Application;)V")
insert("base/BaseReconnectBlueActivity",
       "invoke-virtual {v1}, Landroid/bluetooth/BluetoothDevice;->getAddress()Ljava/lang/String;\n\n"
       "    move-result-object v1\n\n    invoke-interface {v0, v1}, Lcom/yscoco/blue/imp/MoreBleDriver;->isReconnectList(Ljava/lang/String;)Z\n\n"
       "    move-result v0", f"""
    invoke-static {{v1}}, {source}->owns(Ljava/lang/String;)Z
    move-result v2
    if-eqz v2, :allow_direct
    return-void
    :allow_direct""")

# Allow the ordinary instrument screen to open only while the matching stream is live.
insert("ui/home/fragment/DataFragment", ".method private goToMain(Ljava/lang/String;II)V\n    .locals 2", f"""
    invoke-static {{p1}}, {source}->online(Ljava/lang/String;)Z
    move-result v0
    if-eqz v0, :check_ble
    const-class v0, Lcom/yscoco/multimeter/ui/main/MainActivity;
    new-instance v1, Lcom/yscoco/multimeter/bean/MessageBean;
    invoke-direct {{v1, p2, p1, p3}}, Lcom/yscoco/multimeter/bean/MessageBean;-><init>(ILjava/lang/String;I)V
    invoke-virtual {{p0, v0, v1}}, Lcom/yscoco/multimeter/ui/home/fragment/DataFragment;->showActivity(Ljava/lang/Class;Ljava/io/Serializable;)V
    return-void
    :check_ble""")
