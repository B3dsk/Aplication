"""Integration test against a temporary HTTPS server using only synthetic users."""
from pathlib import Path
import tempfile, os, sys, subprocess, ssl, time, urllib.request, urllib.error, json, secrets, concurrent.futures
with tempfile.TemporaryDirectory() as folder:
    root=Path(folder)
    key,cert=root/'key.pem',root/'cert.pem'
    subprocess.run(['openssl','req','-x509','-newkey','rsa:2048','-nodes','-days','1','-subj','/CN=localhost','-addext','subjectAltName=DNS:localhost','-keyout',key,'-out',cert],check=True,stderr=subprocess.DEVNULL)
    ctx=ssl.create_default_context(cafile=str(cert))
    env=dict(os.environ,VCK_ACCOUNTS_DB=str(root/'accounts.db'),VCK_ACCOUNTS_PORT='17443',VCK_ACCOUNTS_LOCAL_ONLY='1',
        ASPNETCORE_Kestrel__Certificates__Default__Path=str(cert),ASPNETCORE_Kestrel__Certificates__Default__KeyPath=str(key))
    cmd=sys.argv[1:]
    password=secrets.token_urlsafe(4)  # six characters; synthetic DEV boundary test
    assert len(password)==6
    bad=subprocess.run(cmd+['init'],env=env,input='12345\n12345\n',text=True,capture_output=True)
    assert bad.returncode!=0 and not (root/'accounts.db').exists()
    subprocess.run(cmd+['init'],env=env,input=(password+'\n')*2,text=True,check=True)
    proc=subprocess.Popen(cmd,env=env,stdout=subprocess.DEVNULL)
    def post(data,token=None,expect=200):
        path='accounts' if token else 'login'
        req=urllib.request.Request('https://localhost:17443/v1/'+path,json.dumps(data).encode(),{'Content-Type':'application/json'})
        if token:req.add_header('Authorization','Bearer '+token)
        try:
            with urllib.request.urlopen(req,context=ctx,timeout=8) as r:
                assert r.status==expect
                return json.loads(r.read() or 'null')
        except urllib.error.HTTPError as ex:
            if ex.code!=expect:raise
    def login(name='admin',secret=password):return post(dict(name=name,password=secret))['token']
    try:
        for i in range(80):
            try:
                first=login()
                break
            except urllib.error.URLError as ex:
                if isinstance(ex,urllib.error.HTTPError) or proc.poll() is not None:raise
                time.sleep(.15)
        else:raise RuntimeError('No server')
        second=login()
        def create(token,name):
            post(dict(action='create',name=name,role='workshop',password=password),token)
        with concurrent.futures.ThreadPoolExecutor(2) as pool:
            list(pool.map(create,[first,second],['ExampleOne','ExampleTwo']))
        for token in (first,second):
            assert {u['name'] for u in post(dict(action='list'),token)}=={'admin','ExampleOne','ExampleTwo'}
        post(dict(action='create',name='TooShort',role='quality',password='12345'),first,409)
        user=login('ExampleTwo')
        post(dict(action='create',name='Forbidden',role='quality',password=password),user,403)
        post(dict(action='create',name='ExampleTwo',role='quality',password=password),first,409)
        post(dict(action='create',name='ExtraAdmin',role='admin',password=password),first,400)
        post(dict(action='reset',name='ExampleTwo',password=password+'x'),second)
        post(dict(action='whoami'),user,401)
        user=login('ExampleTwo',password+'x')
        post(dict(action='update',name='ExampleTwo',active=False),first)
        post(dict(action='whoami'),user,401)
        post(dict(action='delete',name='ExampleTwo'),second)
        assert len(post(dict(action='list'),first))==2
        post(dict(action='logout'),second)
        post(dict(action='list'),second,401)
        post(dict(action='password',name='admin',oldPassword=password,password='12345'),first,409)
        new_password='Adm456'
        post(dict(action='password',name='admin',oldPassword=password,password=new_password),first)
        post(dict(action='whoami'),first,401)
        login(secret=new_password)
        print('PASS: account operations, session revocation and DEV password boundaries')
    finally:
        proc.terminate()
        proc.wait(timeout=10)
