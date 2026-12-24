# A stand-in for a mount's controller: answers the advanced command set's frames, moves in real time, and can be told
# to misbehave.

function New-StandIn {
    $state = @{
        Clock       = [Diagnostics.Stopwatch]::StartNew()
        Version     = '032F24'
        Axes        = @{
            '1' = @{ Position = 9024002.0; Speed = 0.0; Running = $false; Last = 0.0; Energised = $true; GoToEnd = $null; Target = 0.0 }
            '2' = @{ Position = 9024000.0; Speed = 0.0; Running = $false; Last = 0.0; Energised = $true; GoToEnd = $null; Target = 0.0 }
        }
        # What a rate given to an axis that is already running is multiplied by; stopping clears it.
        FaultFactor = 1.0
        # What a rate given to a stopped axis is multiplied by.
        StartFactor = 1.0
        # The counts of a turning axis are reported with up to this much either way, at random.
        Noise       = 0
        Capabilities = '007000'
        # How many of the controller's seconds pass in one of ours.
        TimeScale   = 1.0
        NeverStops  = $false
        RefuseK     = $false
        Echo        = $false
        # :L is acknowledged and does nothing.
        IgnoresL    = $false
        # Commands up to this many get no reply: a line that goes quiet and comes back.
        SilentUntil = 0
        # A reply to a command matching this pattern loses its last character.
        Clip        = $null
        # A rate is taken and the axis does not move.
        Frozen      = $false
        LowVoltage  = $false
        # The capabilities question is refused with this code: 0 is a mount that has no such question.
        RefuseQ     = $null
        # How long, in the controller's seconds, a GoTo takes to show as running.
        GoToLag     = 0.0
        # A command matching this pattern gets no reply.
        Silent      = $null
        # Every command is unanswered once this many have been.
        DiesAfter   = [int]::MaxValue
        Received    = [Collections.Generic.List[string]]::new()
    }

    $transceive = {
        param([string] $command)
        $state.Received.Add($command)
        if ($state.Received.Count -gt $state.DiesAfter) { return $null }
        if ($state.Received.Count -le $state.SilentUntil) { return $null }
        if ($state.Silent -and $command -match $state.Silent) { return $null }

        $now = $state.Clock.Elapsed.TotalSeconds * $state.TimeScale
        foreach ($a in $state.Axes.Values) {
            if ($null -ne $a.GoToEnd) {
                if ($now -ge $a.GoToEnd) { $a.Position = $a.Target; $a.GoToEnd = $null; $a.Running = $false; $a.Speed = 0.0 }
            }
            elseif ($a.Running) { $a.Position += $a.Speed * ($now - $a.Last) }
            $a.Last = $now
        }

        $letter = $command[1]
        $axis = $state.Axes[[string] $command[2]]
        $data = $command.Substring(3)
        $reply = switch -CaseSensitive ($letter) {
            'e' { "=$($state.Version)" }
            'a' { '=00B289' }
            'b' { '=0024F4' }
            'g' { '=01' }
            'q' { $null -ne $state.RefuseQ ? "!$($state.RefuseQ)" : "=$($state.Capabilities)" }
            'K' { if ($state.RefuseK) { '!2' } else { if (-not $state.NeverStops) { $axis.Running = $false; $axis.Speed = 0.0; $axis.GoToEnd = $null }; '=' } }
            'L' { if (-not $state.IgnoresL) { $axis.Running = $false; $axis.Speed = 0.0; $axis.GoToEnd = $null }; '=' }
            'X' {
                if ($data -eq '0001') {
                    $shows = $axis.Running -and -not ($axis.ShowsAt -and $now -lt $axis.ShowsAt)
                    '={0:X8}' -f (($axis.Energised ? 0x40 : 0) -bor ($shows ? 1 : 0) -bor ($state.LowVoltage ? 0x400 : 0))
                }
                elseif ($data -eq '0002') { '=0226C800' }
                elseif ($data -eq '0505') { $axis.Energised = $true; '=' }
                elseif ($data -like '0F*') {
                    $micros = [uint64](3913267418 + [Math]::Round($now * 1e6))
                    $noise = $state.Noise ? (Get-Random -Minimum (-$state.Noise) -Maximum $state.Noise) : 0
                    '={0:X8}{1:X8}{2:X16}' -f [int][Math]::Round($state.Axes['1'].Position + ($state.Axes['1'].Running ? $noise : 0)),
                        [int][Math]::Round($state.Axes['2'].Position + ($state.Axes['2'].Running ? $noise : 0)), $micros
                }
                elseif ($data -like '02*') {
                    $speed = [Convert]::ToInt64($data.Substring(2), 16) / 1024.0
                    $speed *= $axis.Running ? $state.FaultFactor : $state.StartFactor
                    $axis.Speed = $state.Frozen ? 0.0 : $speed; $axis.Running = $true; $axis.GoToEnd = $null; '='
                }
                elseif ($data -like '04*') {
                    $axis.Target = [Convert]::ToInt32($data.Substring(2, 8), 16)
                    $axis.ShowsAt = $now + $state.GoToLag
                    $axis.GoToEnd = $now + $state.GoToLag + 0.3; $axis.Running = $true; $axis.Speed = 0.0; '='
                }
                else { '!0' }
            }
            default { '!0' }
        }
        if ($state.Clip -and $command -match $state.Clip) { $reply = $reply.Substring(0, $reply.Length - 1) }
        if ($state.Echo) { "$command`r$reply`r" } else { "$reply`r" }
    }.GetNewClosure()

    [pscustomobject]@{ State = $state; Transceive = $transceive }
}
