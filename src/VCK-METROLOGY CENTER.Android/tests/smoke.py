"""Install the APK on a clean emulator and exercise the offline flow."""
import subprocess, time, sys, re, xml.etree.ElementTree as ET
def adb(*args):
    return subprocess.check_output(['adb',*args],timeout=45)
def find(label, tap=False):
    for _ in range(6):
        time.sleep(1)
        adb('shell','uiautomator','dump','/sdcard/window.xml')
        tree=ET.fromstring(adb('exec-out','cat','/sdcard/window.xml'))
        for node in tree.iter('node'):
            if label in node.get('text',''):
                if tap:
                    x,y,a,b=map(int,re.findall(r'\d+',node.get('bounds')))
                    adb('shell','input','tap',str((x+a)//2),str((y+b)//2))
                return
    print(adb('logcat','-d','AndroidRuntime:E','*:S').decode())
    raise AssertionError('Missing UI: '+label)
adb('install','-r',sys.argv[1])
adb('shell','am','start','-W','-n','sk.b3d.vck.dev/.MainActivity')
find('Vyskúšať ukážkové údaje',True)
find('M-100',True)
find('Metrologický stav')
adb('shell','input','keyevent','4')
find('Po termíne  1',True)
find('Zobrazené 1 z 6')
print('Android smoke test passed')
