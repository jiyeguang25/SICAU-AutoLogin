param(
    [Parameter(Position = 0)][ValidateSet('on','off','toggle','status','set','band','repair','info','check')][string]$Action = 'status',
    [string]$Ssid,
    [string]$Pass,
    [string]$Band
)
$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }

try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime -ErrorAction Stop
    $null = [Windows.Networking.Connectivity.NetworkInformation, Windows.Networking.Connectivity, ContentType = WindowsRuntime]
    $null = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager, Windows.Networking.NetworkOperators, ContentType = WindowsRuntime]
    $null = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringClient, Windows.Networking.NetworkOperators, ContentType = WindowsRuntime]
} catch {
    Write-Host ('无法加载热点接口(可能没有无线网卡或系统版本过低): ' + $_.Exception.Message)
    exit 1
}
# 频段接口在旧版 Windows 上不存在, 单独加载, 失败就降级
$script:HasBand = $true
try { $null = [Windows.Networking.NetworkOperators.TetheringWiFiBand, Windows.Networking.NetworkOperators, ContentType = WindowsRuntime] }
catch { $script:HasBand = $false }

function Parse-Band {
    param([string]$b)
    if (-not $script:HasBand) { return $null }
    if (-not $b) { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::Auto }
    switch ($b.ToLower()) {
        '2.4'  { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::TwoPointFourGigahertz }
        '2.4g' { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::TwoPointFourGigahertz }
        '24'   { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::TwoPointFourGigahertz }
        '5'    { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::FiveGigahertz }
        '5g'   { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::FiveGigahertz }
        '6'    { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::SixGigahertz }
        '6g'   { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::SixGigahertz }
        default { return [Windows.Networking.NetworkOperators.TetheringWiFiBand]::Auto }
    }
}

function Band-Text {
    param($b)
    if (-not $script:HasBand) { return '不支持' }
    $s = [string]$b
    if ($s -eq 'TwoPointFourGigahertz') { return '2.4 GHz' }
    if ($s -eq 'FiveGigahertz') { return '5 GHz' }
    if ($s -eq 'SixGigahertz') { return '6 GHz' }
    return '自动'
}

# 拿一个"可以共享出去"的网络连接。
#
# ⚠️ 踩过的坑: 以前直接用 GetInternetConnectionProfile() —— 那个是**默认连接**，
# 而热点开着的时候它可能已经变成热点自己那条虚拟连接, 于是 CreateFromConnectionProfile
# 拿到的是热点自己 → 后续读取/配置就失败。现象是「在设置里改过热点信息之后工具就读不到了」。
# 现在改成: 先挑有互联网的、且**不是**热点虚拟网卡(本地连接* / Wi-Fi Direct)的连接;
# 挑不到再退回默认连接。
function Get-Mgr {
    $script:MgrDiag = ''
    $script:MgrPick = ''
    $profiles = $null
    $enumErr = ''
    try { $profiles = [Windows.Networking.Connectivity.NetworkInformation]::GetConnectionProfiles() }
    catch { $enumErr = $_.Exception.Message }

    $all = @()
    if ($profiles) { $all = @($profiles) }
    $hot = 0
    $cands = @()
    foreach ($p in $all) {
        if (-not $p) { continue }
        $name = ''
        try { $name = [string]$p.ProfileName } catch { }
        # 热点自己的虚拟网卡通常叫"本地连接* N", 排除掉
        if (($name -like '本地连接*') -or ($name -like 'Local Area Connection*')) { $hot++; continue }
        $lvl = '?'
        try { $lvl = [string]$p.GetNetworkConnectivityLevel() } catch { }
        $wlan = $false
        try { $wlan = [bool]$p.IsWlanConnectionProfile } catch { }
        # 虚拟交换机网卡(WSL/Hyper-V/Docker/vSwitch)共享不出去: 开机早期它比有线先就绪,
        # 若被选中就会"已开启热点但状态=已关闭"。识别出来, 排序时压到最后。
        $virtual = $false
        if ($name -match '(vEthernet|vSwitch|WSL|Hyper-V|Docker|VirtualBox|VMware)') { $virtual = $true }
        $cands += [pscustomobject]@{ Profile = $p; Name = $name; Level = $lvl; Wlan = $wlan; Virtual = $virtual }
    }
    $script:MgrDiag = ('连接配置 {0} 个(热点虚拟网卡 {1} 个), 可用候选 {2} 个' -f $all.Count, $hot, $cands.Count)
    if ($enumErr) { $script:MgrDiag += ('; 枚举连接配置时报错: ' + $enumErr) }
    if ($cands.Count -gt 0) {
        $script:MgrDiag += ('; 候选: ' + (($cands | ForEach-Object { $_.Name + '=' + $_.Level }) -join ', '))
    }

    # 排序: 有互联网的最合适; 其次是"连着但还没验证出互联网"(开机早期有线网卡正好是这一档);
    # 再退到任何有线; 最后随便一个。老代码只认"第一个 InternetAccess", 挑不到就抓列表里第一个 ——
    # 那很可能是一条**存着但没连**的 WiFi(level=None), 把它共享出去当然不对。
    $ordered = @()
    $ordered += @($cands | Where-Object { $_.Level -eq 'InternetAccess' -and (-not $_.Virtual) })
    $ordered += @($cands | Where-Object { ($_.Level -eq 'LocalAccess' -or $_.Level -eq 'ConstrainedInternetAccess') -and (-not $_.Wlan) -and (-not $_.Virtual) })
    $ordered += @($cands | Where-Object { ($_.Level -eq 'LocalAccess' -or $_.Level -eq 'ConstrainedInternetAccess') -and (-not $_.Virtual) })
    $ordered += @($cands | Where-Object { -not $_.Wlan -and (-not $_.Virtual) })
    # 虚拟网卡只在没有任何物理网卡可用时才考虑
    $ordered += @($cands | Where-Object { $_.Virtual })

    foreach ($c in $ordered) {
        try {
            $mgr = [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager]::CreateFromConnectionProfile($c.Profile)
            $script:MgrPick = ('{0} (level={1})' -f $c.Name, $c.Level)
            return $mgr
        } catch { $script:MgrDiag += ('; 用 {0} 建管理器失败: {1}' -f $c.Name, $_.Exception.Message) }
    }

    # 兜底: 系统默认连接。开机早期这条路经常被拒(Access is denied), 所以只当最后一招,
    # 而且要把它的失败原因也记进诊断里 —— 以前两个 catch 都是空的, 报错只剩这一句, 根本看不出真正卡在哪。
    try {
        $def = [Windows.Networking.Connectivity.NetworkInformation]::GetInternetConnectionProfile()
        if ($def) {
            $script:MgrPick = ([string]$def.ProfileName + ' (系统默认连接)')
            return [Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager]::CreateFromConnectionProfile($def)
        }
    } catch { $script:MgrDiag += ('; 系统默认连接也被拒: ' + $_.Exception.Message) }

    throw ('当前没有可共享的网络连接 —— ' + $script:MgrDiag)
}

# 读热点配置, 失败自动重试。
# 刚才在"设置"里改过热点的, 系统切换状态需要一两秒, 这时候读会失败一次 —— 重试就能过去。
function Get-Retry {
    param([int]$TimeoutSec = 6, [int]$SleepMs = 600)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $last = ''
    $tries = 0
    while ($true) {
        $tries++
        try {
            $mgr = Get-Mgr
            $ap = $mgr.GetCurrentAccessPointConfiguration()
            if ($null -ne $ap -and $null -ne $ap.Ssid) { return @{ mgr = $mgr; ap = $ap } }
            $last = '取到的配置为空'
        } catch { $last = $_.Exception.Message }
        if ((Get-Date) -ge $deadline) { break }
        Start-Sleep -Milliseconds $SleepMs
    }
    throw ('读取热点配置失败(试了 {0} 次, 共 {1} 秒): {2}' -f $tries, $TimeoutSec, $last)
}

# WinRT 拿不到已连设备的名字, 用 ARP 表把 IP/MAC 列出来
function Show-Clients {
    param($mgr)
    $n = 0
    try { $n = $mgr.ClientCount } catch { }
    Write-Host ('已连接   : ' + $n + ' 台')
    try {
        $arp = (arp.exe -a) 2>$null | Out-String
        $found = 0
        foreach ($line in ($arp -split [char]10)) {
            if ($line -match '^\s*(\d+\.\d+\.\d+\.\d+)\s+([0-9a-fA-F-]{17})') {
                $ip = $Matches[1]
                $mac = $Matches[2]
                if ($ip -notlike '192.168.137.*') { continue }
                if ($ip -like '*.255') { continue }
                $ml = $mac.ToLower()
                if ($ml -eq 'ff-ff-ff-ff-ff-ff') { continue }
                if ($ml.StartsWith('01-00-5e')) { continue }
                Write-Host ('   - ' + $ip + '   ' + $mac)
                $found++
            }
        }
        if ($found -eq 0 -and $n -gt 0) { Write-Host '   (ARP 表暂时没有记录, 等几秒重试)' }
    } catch { }
}

function Show-Status {
    $r = Get-Retry
    $mgr = $r.mgr
    $ap = $r.ap
    $state = [string]$mgr.TetheringOperationalState
    if ($state -eq 'On') { Write-Host '热点状态 : 已开启' } else { Write-Host '热点状态 : 已关闭' }
    Write-Host ('热点名称 : ' + $ap.Ssid)
    Write-Host ('热点密码 : ' + $ap.Passphrase)
    try { Write-Host ('热点频段 : ' + (Band-Text $ap.Band)) } catch { Write-Host '热点频段 : 不支持' }
    Write-Host ('最大设备 : ' + $mgr.MaxClientCount)
    if ($state -eq 'On') { Show-Clients $mgr }
}

# 确保 ICS 服务就绪
# SharedAccess (ICS) 是热点 NAT/DHCP/DNS 的核心, 但它默认是 Manual 启动。
# 开热点时如果它还没就绪, 客户端能连上但没网 —— 这是"连得上没网络"的最常见根因。
# 脚本以管理员身份跑时, 顺便把启动类型改成 Automatic, 一劳永逸。
function Ensure-Ics {
    $script:IcsDiag = ''
    $script:IcsNeedAdmin = $false
    $isAdmin = $false
    try {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $isAdmin = (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch { }
    $script:IcsIsAdmin = $isAdmin

    foreach ($svcName in @('SharedAccess', 'icssvc')) {
        $svc = Get-Service -Name $svcName -ErrorAction SilentlyContinue
        if (-not $svc) {
            $script:IcsDiag += ('; ' + $svcName + ' 服务不存在')
            continue
        }
        # 没在跑就拉起来
        if ($svc.Status -ne 'Running') {
            try {
                Start-Service -Name $svcName -ErrorAction Stop
                Start-Sleep -Seconds 2
                $script:IcsDiag += ('; 已启动 ' + $svcName)
            } catch {
                $script:IcsDiag += ('; 启动 ' + $svcName + ' 失败: ' + $_.Exception.Message)
                if (-not $isAdmin) { $script:IcsNeedAdmin = $true }
            }
        }
        # 有管理员权限的话把启动类型改成 Automatic(失败不影响继续)
        try {
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $svcName
            $cur = (Get-ItemProperty $key -Name Start -ErrorAction Stop).Start
            if ($cur -ne 2) {
                if ($isAdmin) {
                    Set-ItemProperty $key -Name Start -Value 2 -ErrorAction Stop
                    $script:IcsDiag += ('; 已把 ' + $svcName + ' 设为自启')
                } else {
                    $script:IcsDiag += ('; ' + $svcName + ' 启动类型是 Manual, 要改成自动需管理员权限')
                    $script:IcsNeedAdmin = $true
                }
            }
        } catch {
            if (-not $isAdmin) { $script:IcsNeedAdmin = $true }
        }
    }
    # ICS 刚启动时需要几秒初始化 NAT 和 DHCP
    if ($script:IcsDiag -ne '') {
        Start-Sleep -Seconds 3
    }
}

# 热点共享前置自检: 把"能不能正常出网"的关键条件逐条列出来, 而不是开完才说"连上没网"。
# 输出 ics.admin / ics.needadmin / ics.services / ics.diag 四行, 程序据此显示"一键提权"引导。
function Check-Ics {
    $isAdmin = $false
    try {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $isAdmin = (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch { }
    Write-Host ('ics.admin=' + $(if ($isAdmin) { '1' } else { '0' }))
    $parts = @()
    $need = $false
    foreach ($svcName in @('SharedAccess', 'icssvc')) {
        $svc = Get-Service -Name $svcName -ErrorAction SilentlyContinue
        if (-not $svc) { $parts += ($svcName + '=不存在'); $need = $true; continue }
        $parts += ($svcName + '=' + $svc.Status)
        if ($svc.Status -ne 'Running') { $need = $true }
        $start = '?'
        try {
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $svcName
            $start = (Get-ItemProperty $key -Name Start -ErrorAction Stop).Start
            $parts += ($svcName + '.start=' + $start)
            if ($start -ne 2 -and -not $isAdmin) { $need = $true }
        } catch { $parts += ($svcName + '.start=未知') }
    }
    Write-Host ('ics.services=' + ($parts -join '; '))
    Write-Host ('ics.needadmin=' + $(if ($need) { '1' } else { '0' }))
}

switch ($Action) {
    # 前置自检: 报告 ICS 服务状态与是否需要管理员权限, 开热点前先跑它
    'check' {
        try { Check-Ics } catch { Write-Host ('error=' + $_.Exception.Message) }
    }

    # 输出成 key=value, 方便程序解析(不依赖系统语言)
    # 读失败时也要给出 error= 一行, 而不是一声不响 —— 否则程序那边只看到空输出，没法告诉用户为什么
    'info' {
        try {
            $r = Get-Retry
            $mgr = $r.mgr
            $ap = $r.ap
            Write-Host ('ssid=' + $ap.Ssid)
            Write-Host ('pass=' + $ap.Passphrase)
            try { Write-Host ('band=' + $ap.Band) } catch { Write-Host 'band=' }
            Write-Host ('state=' + $mgr.TetheringOperationalState)
            Write-Host ('clients=' + $mgr.ClientCount)
            Write-Host ('max=' + $mgr.MaxClientCount)
        } catch {
            Write-Host ('error=' + $_.Exception.Message)
            exit 2
        }
    }

    'status' {
        try { Show-Status } catch { Write-Host ('读不到热点信息: ' + $_.Exception.Message); exit 2 }
    }

    'on' {
        try {
            # 开机那一刻系统的"连接配置"列表经常还没就绪(枚举为空 / 被拒), 所以这里给足 30 秒重试。
            # 以前固定只试 5 次 × 0.8 秒 = 4 秒, 开机那次必然失败, 用户看到的就是"登录后自动开启移动热点"永远开不起来。
            # ICS 服务是热点能不能出网的关键, 先确保它就绪
            Ensure-Ics
            if ($script:IcsDiag) { Write-Host ('ICS: ' + $script:IcsDiag.TrimStart('; ')) }
            if ($script:IcsNeedAdmin) {
                Write-Host '提示: ICS 服务没就绪且需要管理员权限 —— 手机可能连得上但没网。请在主界面点「修复热点」(以管理员身份运行)。'
            }
            $r = Get-Retry -TimeoutSec 30
            $mgr = $r.mgr
            Write-Host ('共享连接: ' + $script:MgrPick)
            if ([string]$mgr.TetheringOperationalState -eq 'On') {
                Write-Host '热点已经是开启状态'
            } else {
                $null = $mgr.StartTetheringAsync()
                # 等热点真正起来 + NAT 就绪, 而不是固定 3 秒
                # NAT 没就绪客户端就连不上网, 这是"能连上没网络"的另一半根因
                $deadline = (Get-Date).AddSeconds(12)
                do {
                    Start-Sleep -Milliseconds 800
                    $st = ''
                    try { $st = [string]$mgr.TetheringOperationalState } catch { }
                } while ($st -ne 'On' -and (Get-Date) -lt $deadline)
                Write-Host '已开启热点'
            }
            Show-Status
        } catch { Write-Host ('开启热点失败: ' + $_.Exception.Message); exit 2 }
    }

    'off' {
        try {
            $r = Get-Retry
            $mgr = $r.mgr
            if ([string]$mgr.TetheringOperationalState -eq 'Off') {
                Write-Host '热点已经是关闭状态'
            } else {
                $null = $mgr.StopTetheringAsync()
                Start-Sleep -Seconds 3
                Write-Host '已关闭热点'
            }
        } catch { Write-Host ('关闭热点失败: ' + $_.Exception.Message); exit 2 }
    }

    'toggle' {
        try {
            $r = Get-Retry
            $mgr = $r.mgr
            if ([string]$mgr.TetheringOperationalState -eq 'On') {
                $null = $mgr.StopTetheringAsync()
                Start-Sleep -Seconds 3
                Write-Host '热点已关闭'
            } else {
                $null = $mgr.StartTetheringAsync()
                Start-Sleep -Seconds 3
                Write-Host '热点已开启'
                Show-Status
            }
        } catch { Write-Host ('切换热点失败: ' + $_.Exception.Message); exit 2 }
    }

    'set' {
        $r = Get-Retry
        $mgr = $r.mgr
        $ap = $r.ap
        $changed = $false
        if ($Ssid) { $ap.Ssid = $Ssid; $changed = $true }
        if ($Pass) {
            if ($Pass.Length -lt 8) { Write-Host 'WiFi 密码至少 8 位'; exit 1 }
            $ap.Passphrase = $Pass; $changed = $true
        }
        if ($Band) { $ap.Band = Parse-Band $Band; $changed = $true }
        if (-not $changed) { Write-Host '没有指定要修改的内容'; exit 1 }
        Write-Host ('正在应用: SSID=' + $ap.Ssid + '  频段=' + (Band-Text $ap.Band))
        $null = $mgr.ConfigureAccessPointAsync($ap)
        Start-Sleep -Seconds 3
        Show-Status
    }

    'band' {
        if (-not $Band) { Write-Host '用法: hotspot band -Band 2.4|5|auto'; exit 1 }
        $r = Get-Retry
        $mgr = $r.mgr
        $ap = $r.ap
        $ap.Band = Parse-Band $Band
        Write-Host ('正在切换到频段: ' + (Band-Text $ap.Band))
        $null = $mgr.ConfigureAccessPointAsync($ap)
        Start-Sleep -Seconds 3
        Show-Status
    }

    'repair' {
        Write-Host '=== 修复移动热点 ==='
        $r = Get-Retry -TimeoutSec 30
        $mgr = $r.mgr
        Write-Host ('共享连接: ' + $script:MgrPick)
        if ([string]$mgr.TetheringOperationalState -eq 'On') {
            $null = $mgr.StopTetheringAsync()
            Start-Sleep -Seconds 3
            Write-Host '已关闭热点'
        }
        if ($Band) {
            $r2 = Get-Retry
            $ap = $r2.ap
            $ap.Band = Parse-Band $Band
            $null = $r2.mgr.ConfigureAccessPointAsync($ap)
            Start-Sleep -Seconds 2
            Write-Host ('频段已设为: ' + (Band-Text $ap.Band))
        }
        try {
            Restart-Service SharedAccess -Force -ErrorAction Stop
            Write-Host '已重启 Internet 连接共享服务'
            # ICS 重启后需要足够时间初始化 NAT 表和 DHCP 处理器
            # 原来只等 2 秒, 不够, 导致热点广播出去了但 NAT 还没准备好
            Start-Sleep -Seconds 6
        } catch {
            Write-Host '跳过重启共享服务(需要管理员权限, 不影响使用)'
            Ensure-Ics
        }
        Start-Sleep -Seconds 2
        $r3 = Get-Retry
        $null = $r3.mgr.StartTetheringAsync()
        # 等热点真正运行起来, 而不是固定 4 秒
        $deadline = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 1000
            $st = ''
            try { $st = [string]$r3.mgr.TetheringOperationalState } catch { }
        } while ($st -ne 'On' -and (Get-Date) -lt $deadline)
        Write-Host '已重新开启热点'
        Show-Status
    }
}
