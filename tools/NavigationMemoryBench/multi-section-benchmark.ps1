param(
 [string]$Exe = 'C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.exe',
 [string]$Label = 'baseline-894',
 [string]$Output = 'V:\ChatGPT Projects\Spankyho Optimizer\artifacts\memory-profile-894\multi-section-baseline.json',
 [int]$Cycles = 8,
 [int]$WarmupCycles = 0,
 [int]$WarmupIdleMs = 0,
 [int]$PauseMs = 105,
 [switch]$ProfileSections,
 [switch]$ProfileManagedHeap,
 [int]$IdleTailMs = 0,
 [int]$IdleSampleMs = 1000,
 [switch]$IdleTailMinimize,
 [switch]$IdleTailRestoreProbe,
 [string]$SectionsCsv = ''
)
$ErrorActionPreference='Stop'
$SWMinimize=6
$SWRestore=9
if($PSVersionTable.PSVersion.Major -lt 7){throw 'Run this benchmark under pwsh 7. Windows PowerShell 5.1 reads this UTF-8 file as ANSI, so every sidebar name with a diacritic silently fails to match.'}
# The shipped exe manifest requires administrator, so the measured process runs at High IL.
# A Medium-IL runner still sees the top-level window and its Win32 proxy panes, but UIPI blocks
# the XAML automation providers, which looks exactly like "the app exposes no UIA tree".
$runnerAdmin=(New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if(-not $runnerAdmin){throw 'Run this benchmark from an elevated pwsh. The Optimizer auto-elevates (requireAdministrator), so an unelevated runner reads only chrome panes with buttons=0 and would wrongly report the app as UI-blind.'}
Add-Type -AssemblyName UIAutomationClient
if($IdleTailMinimize -or $IdleTailRestoreProbe){
  Add-Type -Language CSharp @'
using System;
using System.Runtime.InteropServices;
public static class WinIdleMinimize {
  [DllImport("user32.dll")]
  public static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
  [DllImport("user32.dll")]
  public static extern bool IsIconic(IntPtr hWnd);
}
'@
}
# Exactly MainWindow.Shell.cs MainSectionItems. 'Changelog' is deliberately absent: it is an
# Overview card action that only exists while Přehled is rendered, so it is not a sidebar section.
$names=@('Přehled','Systémové tweaky','Power Plan','Internet / Síť','GPU / Display','Úložiště / NVMe','USB / HID','Ventilátory','Po spuštění','UI / Explorer','Personalizace','Windows Update','Spotify / Spicetify','Soukromí','AI Debloater','AI System Runtime','Defender','Debloater','Fixer','Nastavení')
if($SectionsCsv){
  $selected=@($SectionsCsv.Split(',') | ForEach-Object {$_.Trim()} | Where-Object {$_})
  if($selected.Count -lt 2 -or @($selected | Select-Object -Unique).Count -ne $selected.Count){
    throw 'SectionsCsv must contain at least two distinct sidebar button names'
  }
  foreach($section in $selected){if($names -cnotcontains $section){throw ('Unknown sidebar section: '+$section)}}
  $names=$selected
}
if(@(Get-Process -Name SpankyhoOptimizer -ErrorAction SilentlyContinue).Count){throw 'Other Optimizer process running'}
$pr=Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) -PassThru
try{
  for($i=0;$i -lt 80;$i++){Start-Sleep -Milliseconds 100;$pr.Refresh();if($pr.HasExited){throw 'App exited early'};if($pr.MainWindowHandle){break}}
  if(!$pr.MainWindowHandle){throw 'App main window missing'}
  $root=[System.Windows.Automation.AutomationElement]::RootElement
  $cond=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$pr.Id)
  $win=$null
  for($i=0;$i -lt 40;$i++){$win=$root.FindFirst([System.Windows.Automation.TreeScope]::Children,$cond);if($win){break};Start-Sleep -Milliseconds 100}
  if(!$win){throw 'UIAutomation window missing'}
  $nav=@{}
  $navEl=@{}
  $rawView=[System.Windows.Automation.TreeWalker]::RawViewWalker
  $buttonCondition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)
  for($attempt=0;$attempt -lt 80;$attempt++){
    $nav.Clear()
    $navEl.Clear()
    $list=$win.FindAll([System.Windows.Automation.TreeScope]::Descendants,$buttonCondition)
    foreach($button in $list){
      $buttonName=$button.Current.Name
      if($names -ccontains $buttonName){
        $nav[$buttonName]=$button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $navEl[$buttonName]=$button
      }
    }
    if($attempt -eq 0){Write-Host ('UIA_DIAG requested='+$names.Count+' matched='+$nav.Count+' keys='+($nav.Keys -join '|'))}
    if($nav.Count -eq $names.Count){break}
    Start-Sleep -Milliseconds 100
  }
  if($nav.Count -ne $names.Count){
    $sessionId=[Diagnostics.Process]::GetCurrentProcess().SessionId
    $appSession=$pr.SessionId
    $ownDesktop=[Environment]::UserInteractive
    Write-Warning ('UIA_SESSION_DIAG runnerSession='+$sessionId+' appSession='+$appSession+' userInteractive='+$ownDesktop)
    $availableNames=@($list | ForEach-Object {$_.Current.Name} | Where-Object {$_} | Select-Object -Unique)
    $allElements=$win.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
    $windowClass=$win.Current.ClassName
    $rawChildren=@()
    $rawChild=$rawView.GetFirstChild($win)
    while($null -ne $rawChild -and $rawChildren.Count -lt 30){
      $rawChildren+=($rawChild.Current.ControlType.ProgrammaticName+':'+$rawChild.Current.Name+':'+$rawChild.Current.ClassName)
      $rawChild=$rawView.GetNextSibling($rawChild)
    }
    Write-Warning ('UIA_RAW_CHILDREN '+($rawChildren -join ' | '))
    $bridge=$win.FindFirst([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty,'Microsoft.UI.Content.DesktopChildSiteBridge'))
    if($null -ne $bridge){
      $bridgeButtons=$bridge.FindAll([System.Windows.Automation.TreeScope]::Descendants,$buttonCondition)
      $bridgeNodes=$bridge.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
      $bridgeRawFirst=$rawView.GetFirstChild($bridge)
      Write-Warning ('UIA_BRIDGE_DIAG buttons='+$bridgeButtons.Count+' descendants='+$bridgeNodes.Count+' rawFirst='+$(if($bridgeRawFirst){$bridgeRawFirst.Current.ControlType.ProgrammaticName+':'+$bridgeRawFirst.Current.ClassName}else{'none'}))
    }
    $windowName=$win.Current.Name
    $treeKinds=@($allElements | ForEach-Object { $_.Current.ControlType.ProgrammaticName+':'+$_.Current.Name } | Select-Object -First 12)
    Write-Warning ('UIA_TREE_NODES '+($treeKinds -join ' | '))
    Write-Warning ('UIA_TREE_DIAG window='+$windowName+' class='+$windowClass+' descendants='+$allElements.Count+' buttons='+$list.Count+' pid='+$pr.Id)
    $diagnostic=if($list.Count -eq 0 -and $allElements.Count -le 5){
      'UIA XAML content unavailable (outer WinUI bridge only): descendants='+$allElements.Count+'; buttons=0; an unelevated runner gets this from the elevated app because UIPI blocks the providers, so re-check elevation before blaming the XAML accessibility provider'
    }else{
      'Sidebar incomplete after 8s: matched='+$nav.Count+'/'+$names.Count+'; buttonsFound='+$list.Count+'; available='+($availableNames -join ' | ')
    }
    Write-Warning $diagnostic
    throw $diagnostic
  }
  if($WarmupCycles -lt 0 -or $WarmupCycles -gt 30){throw 'Invalid warmup cycle count'}
  # Navigation re-parents the WinUI content root, which can invalidate a cached UIA pattern, and
  # the sidebar recycles items outside its viewport, so a bottom entry can leave the tree.
  # Re-resolving or scrolling for that button is tooling recovery, not a measured application failure.
  $navCounters=@{stale=0;settle=0;scroll=0;lost=0}
  $lostSections=@{}
  $lossDumped=$false
  $actionsDone=0
  $navScroller='NOT_LOOKED'
  function Set-NavScroller{
    # Cache the sidebar viewport now: after a navigation the initially discovered button is
    # disconnected and TreeWalker.GetParent throws "target element is no longer available".
    $script:navScroller=$null
    $walker=[System.Windows.Automation.TreeWalker]::ControlViewWalker
    foreach($seed in @($script:navEl.Values)){
      $node=$seed
      try{
        for($depth=0;$depth -lt 12 -and $null -ne $node;$depth++){
          $node=$walker.GetParent($node)
          if($null -eq $node){break}
          try{
            $candidate=$node.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
            if($candidate.Current.VerticallyScrollable){$script:navScroller=$candidate; return}
          }catch{}
        }
      }catch{}
      break
    }
  }
  Set-NavScroller
  if($null -eq $navScroller){Write-Warning 'UIA_SCROLLER none; virtualised sidebar items cannot be scrolled into view'}else{Write-Host 'UIA_SCROLLER ok'}
  function Find-NavButton([string]$name){
    # While a navigation swaps the content root, UIA can briefly report no descendants at all.
    for($try=0;$try -lt 60;$try++){
      $hit=@($script:win.FindAll([System.Windows.Automation.TreeScope]::Descendants,$script:buttonCondition)) |
        Where-Object { $_.Current.Name -ceq $name } | Select-Object -First 1
      if($null -ne $hit){
        if($try -gt 0){$script:navCounters.settle = $script:navCounters.settle + 1}
        return $hit
      }
      if($null -ne $script:navScroller){
        # Bottom entries are virtualized away when the selection sits above them, so nudge the
        # viewport down and, if that did not realize the item, back to the top.
        $percent=if($try -eq 10){100.0}elseif($try -eq 30){0.0}else{$null}
        if($null -ne $percent){
          try{$script:navScroller.SetScrollPercent(-1,$percent);$script:navCounters.scroll = $script:navCounters.scroll + 1}catch{}
        }
      }
      Start-Sleep -Milliseconds 50
    }
    return $null
  }
  function Invoke-Nav([string]$name){
    try { $script:nav[$name].Invoke(); return $true } catch { $script:navCounters.stale = $script:navCounters.stale + 1 }
    $fresh=Find-NavButton $name
    if($null -eq $fresh){
      $script:navCounters.lost = $script:navCounters.lost + 1
      $script:lostSections[$name]=1+[int]$script:lostSections[$name]
      if(-not $script:lossDumped){
        $script:lossDumped=$true
        # A sidebar button missing with no application error is a UIA tree gap, so record what the
        # query did see; that keeps the two causes distinguishable after the run.
        $seen=@($script:win.FindAll([System.Windows.Automation.TreeScope]::Descendants,$script:buttonCondition))
        $present=@($seen | ForEach-Object {$_.Current.Name} | Where-Object {$script:names -ccontains $_})
        Write-Warning ('UIA_LOSS_DIAG lost='+$name+' buttonsFound='+$seen.Count+' present='+($present -join '|'))
      }
      return $false
    }
    $script:nav[$name]=$fresh.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $script:navEl[$name]=$fresh
    try {
      $script:nav[$name].Invoke(); return $true
    } catch {
      $script:navCounters.lost = $script:navCounters.lost + 1
      $script:lostSections[$name]=1+[int]$script:lostSections[$name]
      return $false
    }
  }
  for($warm=0;$warm -lt $WarmupCycles;$warm++){
    foreach($name in $names){if(Invoke-Nav $name){Start-Sleep -Milliseconds $PauseMs}}
  }
  if($WarmupIdleMs -lt 0 -or $WarmupIdleMs -gt 60000){throw 'WarmupIdleMs must be 0..60000'}
  if($WarmupIdleMs -gt 0){Start-Sleep -Milliseconds $WarmupIdleMs}
  $samples=@()
  $managedSamples=@()
  $bySection=@{}
  if($ProfileSections){foreach($name in $names){$bySection[$name]=[ordered]@{cpuMs=0.0;wallMs=0.0;count=0;wsDeltaMiB=0.0;privateDeltaMiB=0.0;handlesDelta=0}}}
  $pr.Refresh()
  $startWs=$pr.WorkingSet64;$startPriv=$pr.PrivateMemorySize64
  $startCpu=$pr.TotalProcessorTime.TotalMilliseconds
  $sw=[Diagnostics.Stopwatch]::StartNew()
  for($cycle=1;$cycle -le $Cycles;$cycle++){
    foreach($name in $names){
      # A dead process reports zero working set and null handles, so an un watched run would keep
      # "measuring" hundreds of seconds of nothing. Checking per action names the section at fault.
      if($pr.HasExited){throw ('APP_EXITTED cycle='+$cycle+' nextSection='+$name+' completedActions='+$actionsDone+' exitCode='+$pr.ExitCode)}
      if($ProfileSections){$pr.Refresh();$sectionCpuStart=$pr.TotalProcessorTime.TotalMilliseconds;$sectionWsStart=$pr.WorkingSet64;$sectionPrivateStart=$pr.PrivateMemorySize64;$sectionHandleStart=$pr.HandleCount;$sectionTime=[Diagnostics.Stopwatch]::StartNew()}
      $invoked=Invoke-Nav $name
      if(-not $invoked){if($ProfileSections){$sectionTime.Stop()};continue}
      $actionsDone++
      Start-Sleep -Milliseconds $PauseMs
      if($ProfileSections){
        $sectionTime.Stop();$pr.Refresh()
        $bySection[$name].cpuMs+=$pr.TotalProcessorTime.TotalMilliseconds-$sectionCpuStart
        $bySection[$name].wallMs+=$sectionTime.Elapsed.TotalMilliseconds
        $bySection[$name].wsDeltaMiB+=($pr.WorkingSet64-$sectionWsStart)/1MB
        $bySection[$name].privateDeltaMiB+=($pr.PrivateMemorySize64-$sectionPrivateStart)/1MB
        $bySection[$name].handlesDelta+=$pr.HandleCount-$sectionHandleStart
        $bySection[$name].count++
      }
    }
    $pr.Refresh()
    $sample=[ordered]@{cycle=$cycle;workingSetMiB=[math]::Round($pr.WorkingSet64/1MB,2);privateMiB=[math]::Round($pr.PrivateMemorySize64/1MB,2);handles=$pr.HandleCount;cpuMs=[math]::Round($pr.TotalProcessorTime.TotalMilliseconds-$startCpu,1);elapsedMs=$sw.ElapsedMilliseconds}
    $samples+=$sample
    if($ProfileManagedHeap){
      # Read-only CLR counters; inaccessible runtimes are reported as null.
      $managed=[ordered]@{cycle=$cycle;gcHeapMiB=$null;gen2Count=$null;status='NOT_AVAILABLE'}
      try{
        $counter=Get-Counter -Counter '\\.NET CLR Memory(SpankyhoOptimizer)\\# Bytes in all Heaps' -ErrorAction Stop
        $managed.gcHeapMiB=[math]::Round($counter.CounterSamples[0].CookedValue/1MB,2)
        $managed.status='AVAILABLE'
      }catch{}
      $managedSamples+=$managed
    }
    Write-Host ('CYCLE '+($sample|ConvertTo-Json -Compress))
    Write-Host ('UIA_RECOVERY cycle='+$cycle+' stale='+$navCounters.stale+' settle='+$navCounters.settle+' scroll='+$navCounters.scroll)
  }
  $sw.Stop();$pr.Refresh()
  $endCpuMs=$pr.TotalProcessorTime.TotalMilliseconds
  $endWs=$pr.WorkingSet64
  $endPrivate=$pr.PrivateMemorySize64
  $idleCpuMs=$null;$idleFinalWsMiB=$null;$idleFinalPrivateMiB=$null;$idleHandleCount=$null
  $idleSamples=@()
  $restoreSamples=@()
  if($IdleTailMs -gt 0){
    if($IdleSampleMs -lt 200 -or $IdleSampleMs -gt 60000){throw 'IdleSampleMs must be 200..60000'}
    if($IdleTailMinimize){
      # Background-only maintenance (page-cache TTL sweep, working-set trim) is
      # gated on the window not being in the foreground. Measuring it requires an
      # external minimize because no other window reliably wins focus here.
      # ShowWindowAsync returns the PREVIOUS visibility, so it cannot prove the
      # minimize landed; IsIconic does.
      $null=[WinIdleMinimize]::ShowWindowAsync($pr.MainWindowHandle,$SWMinimize)
      Start-Sleep -Milliseconds 1500
      if(-not [WinIdleMinimize]::IsIconic($pr.MainWindowHandle)){throw 'Measured window is not minimized after ShowWindowAsync'}
      Write-Host 'IDLE_TAIL_MINIMIZED iconic=True'
    }
    $idleElapsed=0;$previousCpuMs=$endCpuMs
    while($idleElapsed -lt $IdleTailMs){
      $step=[math]::Min($IdleSampleMs,$IdleTailMs-$idleElapsed)
      Start-Sleep -Milliseconds $step
      $idleElapsed+=$step
      $pr.Refresh()
      $nowCpuMs=$pr.TotalProcessorTime.TotalMilliseconds
      $idleSamples+=([ordered]@{
        elapsedMs=$idleElapsed
        cpuDeltaMs=[math]::Round($nowCpuMs-$previousCpuMs,2)
        workingSetMiB=[math]::Round($pr.WorkingSet64/1MB,2)
        privateMiB=[math]::Round($pr.PrivateMemorySize64/1MB,2)
        handles=$pr.HandleCount
      })
      $previousCpuMs=$nowCpuMs
    }
    $idleCpuMs=[math]::Round($previousCpuMs-$endCpuMs,2)
    $idleFinalWsMiB=[math]::Round($pr.WorkingSet64/1MB,2)
    $idleFinalPrivateMiB=[math]::Round($pr.PrivateMemorySize64/1MB,2)
    $idleHandleCount=$pr.HandleCount
    if($IdleTailRestoreProbe){
      # A soft trim only promises RAM back; what it may cost is the first interaction
      # after the window comes forward, when the evicted pages fault back in. Measure
      # that directly instead of reasoning about it: restore the window and time the
      # next navigations, including how much working set each click reads back.
      $probeSections=@('Přehled','Power Plan','GPU / Display')
      foreach($section in $probeSections){if($names -cnotcontains $section){throw ('Restore probe section not measured: '+$section)}}
      [void][WinIdleMinimize]::ShowWindowAsync($pr.MainWindowHandle,$SWRestore)
      Start-Sleep -Milliseconds 1500
      if([WinIdleMinimize]::IsIconic($pr.MainWindowHandle)){throw 'Measured window is still minimized after restore'}
      Write-Host 'IDLE_TAIL_RESTORED iconic=False'
      foreach($name in $probeSections){
        if($pr.HasExited){throw ('APP_EXITTED restore probe section='+$name)}
        $pr.Refresh()
        $probeWsStart=$pr.WorkingSet64
        $probeCpuStart=$pr.TotalProcessorTime.TotalMilliseconds
        $probeTime=[Diagnostics.Stopwatch]::StartNew()
        $navigated=Invoke-Nav $name
        $probeTime.Stop()
        Start-Sleep -Milliseconds $PauseMs
        $pr.Refresh()
        $restoreSamples+=([ordered]@{
          section=$name
          navigated=[bool]$navigated
          wallMs=$probeTime.ElapsedMilliseconds
          cpuMs=[math]::Round($pr.TotalProcessorTime.TotalMilliseconds-$probeCpuStart,1)
          wsBeforeMiB=[math]::Round($probeWsStart/1MB,2)
          wsAfterMiB=[math]::Round($pr.WorkingSet64/1MB,2)
        })
        Write-Host ('RESTORE_PROBE '+($restoreSamples[-1]|ConvertTo-Json -Compress))
      }
    }
  }
  $result=[ordered]@{
    label=$Label;cycles=$Cycles;warmupCycles=$WarmupCycles;warmupIdleMs=$WarmupIdleMs;sections=$names;actions=$Cycles*$names.Count;pauseMs=$PauseMs;profileSections=[bool]$ProfileSections
    baselineWsMiB=[math]::Round($startWs/1MB,2);finalWsMiB=[math]::Round($endWs/1MB,2)
    wsGrowthMiB=[math]::Round(($endWs-$startWs)/1MB,2)
    baselinePrivateMiB=[math]::Round($startPriv/1MB,2);finalPrivateMiB=[math]::Round($endPrivate/1MB,2)
    privateGrowthMiB=[math]::Round(($endPrivate-$startPriv)/1MB,2)
    processCpuMs=[math]::Round($endCpuMs-$startCpu,1);wallMs=$sw.ElapsedMilliseconds;samples=$samples
    uiaStaleRetries=$navCounters.stale;uiaSettleWaits=$navCounters.settle;uiaScrollNudges=$navCounters.scroll
    actionsCompleted=$actionsDone;uiaLostActions=$navCounters.lost;lostSections=$lostSections
    sectionCpuProfile=if($ProfileSections){$bySection}else{$null}
    profileManagedHeap=[bool]$ProfileManagedHeap;managedHeapSamples=$managedSamples
    idleTailMs=$IdleTailMs;idleSampleMs=$IdleSampleMs;idleCpuMs=$idleCpuMs
    idleTailMinimize=[bool]$IdleTailMinimize
    idleTailRestoreProbe=[bool]$IdleTailRestoreProbe
    restoreFirstWallMs=if($restoreSamples.Count){$restoreSamples[0].wallMs}else{$null}
    restoreSamples=$restoreSamples
    idleFinalWsMiB=$idleFinalWsMiB;idleFinalPrivateMiB=$idleFinalPrivateMiB;idleHandleCount=$idleHandleCount
    idleSamples=$idleSamples
  }
  [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output))|Out-Null
  [IO.File]::WriteAllText($Output,($result|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
  Write-Host ('BENCH_FINAL '+($result|ConvertTo-Json -Compress -Depth 4))
} finally {
  # Do not mask the original UIAutomation failure with a secondary shutdown error.
  if(!$pr.HasExited){
    try {
      $ok=$pr.CloseMainWindow()
      if(!$ok -or !$pr.WaitForExit(3000)){
        Write-Warning 'Benchmark-owned GUI did not close gracefully; cleaning up only its process.'
        $pr.Kill()
        $null=$pr.WaitForExit(5000)
      }
    }catch{Write-Warning ('Benchmark-owned GUI cleanup failed: '+$_.Exception.Message)}
  }
}
