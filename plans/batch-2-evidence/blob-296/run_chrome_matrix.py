import subprocess, time, sys

evidence = r'C:\dev\nct-fix-worker-blob\evidence'
srv = subprocess.Popen([sys.executable, '-m', 'http.server', '8941',
                        '--directory', evidence])
time.sleep(2)
try:
    o = subprocess.run(
        [r'C:\dev\chrome-for-testing\158.0.8127.88\chrome-win64\chrome.exe',
         '--headless', '--disable-gpu', '--dump-dom',
         '--virtual-time-budget=30000',
         'http://127.0.0.1:8941/worker-matrix.html'],
        capture_output=True, text=True, timeout=180)
    open(evidence + r'\chrome-worker-matrix.html', 'w', encoding='utf-8').write(o.stdout)
    print('stdout bytes:', len(o.stdout))
    print('stderr tail:', o.stderr[-300:])
    for line in o.stdout.splitlines():
        if 'id="result"' in line:
            print(line[:3000])
            break
finally:
    srv.terminate()
