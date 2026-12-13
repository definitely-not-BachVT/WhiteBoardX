# Đóng gói bản chạy được trên máy không cài Python/.NET: dist\WhiteBoardX\ và dist\WhiteBoardX-win-x64.zip
# Chạy: powershell -ExecutionPolicy Bypass -File tools\package.ps1
# Cần sẵn trên máy đóng gói: .NET SDK, Python 3.13 (cùng nhánh với venv), venv và model trong tools\hwr_bench.
param([string]$PythonHome = 'C:\Program Files\Python313')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$bench = Join-Path $repo 'tools\hwr_bench'
$dist = Join-Path $repo 'dist'
$out = Join-Path $dist 'WhiteBoardX'
$ai = Join-Path $out 'ai'
$py = Join-Path $ai 'python'
$site = Join-Path $py 'Lib\site-packages'
$venvSite = Join-Path $bench '.venv\Lib\site-packages'
$model = Join-Path $bench 'models\texteller'
foreach ($need in "$PythonHome\python313.dll", "$venvSite\onnxruntime", "$model\tokenizer.json") {
    if (!(Test-Path $need)) { throw "Thiếu $need" }
}
function Copy-Tree($from, $to, $skip) {
    robocopy $from $to /E /NFL /NDL /NJH /NJS /NP /XD __pycache__ $skip | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy lỗi $LASTEXITCODE : $from" }
}

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
dotnet publish (Join-Path $repo 'win-app\Wbx.App') -c Release -r win-x64 --self-contained -p:Platform=x64 -o $out
if ($LASTEXITCODE) { throw 'dotnet publish lỗi' }
# publish không chép tài nguyên giao diện của app: thiếu nó thì thoát ngay khi mở.
Copy-Item (Join-Path $repo 'win-app\Wbx.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\WhiteBoardX.pri') $out

# CPython: chỉ phần chạy. Bỏ tkinter, test, pip.
New-Item -ItemType Directory -Force $py | Out-Null
foreach ($f in 'python.exe', 'python3.dll', 'python313.dll', 'vcruntime140.dll', 'vcruntime140_1.dll', 'LICENSE.txt') {
    Copy-Item "$PythonHome\$f" $py
}
Copy-Tree "$PythonHome\DLLs" "$py\DLLs" @()
Copy-Tree "$PythonHome\Lib" "$py\Lib" @("$PythonHome\Lib\site-packages", "$PythonHome\Lib\test",
    "$PythonHome\Lib\tkinter", "$PythonHome\Lib\idlelib", "$PythonHome\Lib\ensurepip", "$PythonHome\Lib\turtledemo")
# Máy lớp học có thể không có Visual C++ Redistributable (onnxruntime cần msvcp140).
foreach ($f in 'msvcp140.dll', 'msvcp140_1.dll') { Copy-Item "$env:SystemRoot\System32\$f" $py }

# Chỉ thư viện service.py dùng; giữ *.dist-info (giấy phép).
foreach ($name in 'numpy', 'numpy.libs', 'onnxruntime', 'PIL', 'sympy', 'mpmath', 'tokenizers', 'psutil') {
    Copy-Tree "$venvSite\$name" "$site\$name" @()
    $info = Get-ChildItem $venvSite -Directory -Filter '*.dist-info' | Where-Object { ($_.Name -split '-')[0] -eq $name }
    foreach ($d in $info) { Copy-Tree $d.FullName "$site\$($d.Name)" @() }
}

# ._pth: bỏ qua PYTHONHOME/PYTHONPATH/site người dùng của máy đích. ".." = thư mục ai chứa service.py.
"Lib`nDLLs`n.`nLib\site-packages`n.." | Set-Content "$py\python313._pth" -Encoding ascii

foreach ($f in 'service.py', 'recognizer.py', 'download.py', 'normalize.py', 'metric.py', 'solver.py') {
    Copy-Item "$bench\$f" $ai
}
Copy-Tree $model "$ai\models\texteller" @()
Copy-Item (Join-Path $PSScriptRoot 'licenses\*') "$ai\models\texteller"
# Biên dịch sẵn (thư mục cài có thể chỉ đọc). unchecked-hash: zip làm lệch giờ file, .pyc theo mtime sẽ bị coi là cũ.
& "$py\python.exe" -m compileall -q -f --invalidation-mode unchecked-hash $ai | Out-Null
if ($LASTEXITCODE) { throw 'compileall lỗi' }

$zip = Join-Path $dist 'WhiteBoardX-win-x64.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($out, $zip, 'Optimal', $true)
$size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
'Xong: {0} ({1:N0} MB), {2} ({3:N0} MB)' -f $out, $size, $zip, ((Get-Item $zip).Length / 1MB)
