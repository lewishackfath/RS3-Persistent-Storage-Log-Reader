#!/usr/bin/perl
# Independent macOS reader. RuneScape never loads or invokes this script.
use strict;
use warnings;
use FindBin qw($RealBin);
use File::Temp qw(tempdir);
use POSIX qw(strftime);
use Fcntl qw(O_RDONLY O_NOFOLLOW);

umask 0077;
my $home = $ENV{HOME} or die "Home folder unavailable.\n";
my $jagex = $ENV{RS3_JAGEX_ROOT} || "$home/Jagex";
$jagex =~ s{/+$}{};
die "Choose an absolute Jagex folder.\n" unless $jagex =~ m{^/(?:.*/)?Jagex$}i;
my $now = time;
my $cutoff = $now - 72 * 3600;
my $tail_size = 128 * 1024;
my $max_files = 20;
my (@logs, %messages, %rules);
my $unreadable = 0;

sub read_rules {
    open my $in, '<', "$RealBin/filters.txt" or die "Extract the entire ZIP before running the reader.\n";
    while (<$in>) {
        s/[\r\n]+\z//;
        next if /^#/ || !length;
        my ($key, $pattern) = split /=/, $_, 2;
        $rules{$key} = $key eq 'record' ? qr/$pattern/ : qr/$pattern/i;
    }
    for (qw(record root skip logdir logfile private)) {
        die "Missing reader filter.\n" unless exists $rules{$_};
    }
    open my $list, '<', "$RealBin/messages.txt" or die "Missing messages.txt. Extract the entire ZIP.\n";
    while (<$list>) {
        s/[\r\n]+\z//;
        $messages{$_} = 1 if length;
    }
}

# Reject linked parents as well as linked files. Never search the whole home directory.
sub linked {
    my ($path) = @_;
    while ($path ne '' && $path ne $home) {
        return 1 if -l $path;
        $path =~ s{/[^/]+$}{} or last;
    }
    return 0;
}

sub utc { return strftime('%Y-%m-%d %H:%M:%S UTC', gmtime($_[0])); }

sub diagnostics {
    my ($db) = @_;
    return "Database not found.\n" unless -f $db;
    return "Skipped linked database.\n" if linked($db) || grep { -l "$db-$_" } qw(wal shm journal);
    # Plugin IDs differ between developer and Hub installs. Filter by key, tag
    # and size in SQLite, then validate each fixed message independently.
    my $sql = q{
        SELECT CAST(Value AS TEXT) FROM DataStore
        WHERE Key = 'diagnostics.v1' AND length(CAST(Value AS BLOB)) <= 2048
          AND instr(CAST(Value AS TEXT), '[BetterUI - Grim Gem and Portal ') = 1
        LIMIT 16;
    };
    my $error = "Read failed. Quit RuneScape and retry.\n";
    open my $rows, '-|', '/usr/bin/sqlite3', '-readonly', '-batch', '-bail',
        '-init', '/dev/null', '-noheader', $db, $sql or return $error;
    my @records;
    while (my $line = <$rows>) {
        chomp $line;
        next if length($line) > 256;
        push @records, $line if $line =~ $rules{record} && exists $messages{$1};
    }
    close $rows or return $error;
    return @records ? join("\n", @records) . "\n" : "No recognised saved diagnostics.\n";
}

sub scan {
    my ($dir, $source, $in_logs, $depth) = @_;
    return if $depth > 12 || -l $dir;
    opendir(my $dh, $dir) or do { ++$unreadable; return };
    while (defined(my $name = readdir $dh)) {
        next if $name =~ /^\./ || $name =~ $rules{skip};
        my $path = "$dir/$name";
        next if -l $path;
        if (-d $path) {
            my $group = $name =~ /launcher/i ? 'Launcher'
                : $name =~ /^RuneScape-BETA$/i ? 'RuneScape-BETA'
                : $name =~ /^RuneScape$/i ? 'RuneScape' : $source;
            scan($path, $group, $in_logs || scalar($name =~ $rules{logdir}), $depth + 1);
        } elsif (-f $path && ($name =~ $rules{logfile} || ($in_logs && $name =~ /\.txt$/i))) {
            next unless $in_logs || $depth == 0 || $name =~ /^(?:rs2client|runescape|launcher)[._-]/i
                || $dir =~ m{/(?:RuneScape(?:-BETA)?|launcher)$}i;
            my @stat = stat $path;
            next unless @stat && $stat[7] > 0 && $stat[9] >= $cutoff && $stat[9] <= $now;
            push @logs, [$path, $stat[9], $source];
        }
    }
    closedir $dh;
}

sub discover {
    scan($jagex, 'Jagex', 0, 0) if -d $jagex && !linked($jagex);
    for my $folder ('Application Support', 'Logs') {
        my $base = "$home/Library/$folder";
        next if !-d $base || linked($base);
        opendir(my $dh, $base) or do { ++$unreadable; next };
        while (defined(my $name = readdir $dh)) {
            next unless $name =~ $rules{root} && -d "$base/$name" && $name !~ $rules{skip};
            scan("$base/$name", $name =~ /launcher/i ? 'Launcher' : 'Jagex', $folder eq 'Logs', 0);
        }
        closedir $dh;
    }
}

sub excerpt {
    my ($path) = @_;
    return if linked($path) || !-f $path;
    sysopen(my $fh, $path, O_RDONLY | O_NOFOLLOW) or return;
    my $size = -s $fh;
    return unless $size;
    my $offset = $size > $tail_size ? $size - $tail_size : 0;
    seek($fh, $offset, 0) or return;
    read($fh, my $text, $tail_size) or return;
    return if $text =~ /\0/;
    # Drop the first partial line so no clipped field loses its privacy marker.
    $text =~ s/\A[^\n]*(?:\n|\z)// if $offset;
    my @lines = grep { length($_) <= 1024 && /\S/ && !/$rules{private}/ } split /\r?\n/, $text;
    return @lines ? join("\n", @lines) . "\n" : '';
}

read_rules();
my $root = "$home/RS3 Log Reports";
die "Cannot create report folder.\n" if -l $root || (!-d $root && !mkdir $root);
my $out = tempdir(strftime('%Y%m%d-%H%M%S-', gmtime($now)) . 'XXXXXX', DIR => $root, CLEANUP => 0);
open my $summary, '>', "$out/BetterUI.txt" or die "Cannot save BetterUI.txt.\n";
print $summary "BetterUI - Grim Gem and Portal | macOS | ", utc($now), "\n";
for my $client ('RuneScape', 'RuneScape-BETA') {
    my $result = diagnostics("$jagex/$client/plugins/PluginData.db");
    print $summary "\n[$client]\n$result";
    print "$client - ", $result =~ /^\[/ ? "Saved diagnostics found.\n" : $result;
}
close $summary or die "Failed to save BetterUI.txt.\n";

discover();
open my $report, '>', "$out/Jagex-review.txt" or die "Cannot save Jagex-review.txt.\n";
print $report "Private. Review before sharing. Sensitive lines may remain.\n",
    "macOS | ", utc($now), " | last 72 hours | up to 128 KiB per file\n";
my ($saved, $empty) = (0, 0);
for my $log (sort { $b->[1] <=> $a->[1] || $a->[0] cmp $b->[0] } @logs) {
    last if $saved >= $max_files;
    my $body = excerpt($log->[0]);
    if (!defined $body) { ++$unreadable; next }
    if (!length $body) { ++$empty; next }
    ++$saved;
    print $report "\n--- $log->[2] #$saved | modified ", utc($log->[1]), " ---\n$body";
}
my $counts = "\nRecent candidates: " . scalar(@logs) . ". Excerpts: $saved. Filtered: $empty. Unreadable or binary: $unreadable.\n";
print $report $counts;
close $report or die "Failed to save Jagex-review.txt.\n";
print $counts, "Saved to $out\nStart with BetterUI.txt. Never share PluginData.db. Nothing was uploaded.\n";
system('/usr/bin/open', $out) if -t STDOUT;
