# MPL-2.0
# Run in a child PowerShell so compiler paths and build flags never affect the caller.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$runtimeSha256 = '2553D71226C96F97AED09D899FE9D530FFAB726187C5D2C0BA87228901968BD6'
$name = 'wgpu_native-release.dll'
# Keep the offline input name stable. Both Windows bridges import only the
# private name so an older runtime loaded into the process cannot satisfy it.
$target = Join-Path $WorkDirectory "deps/wgpu/resources/Unphased.Wgpu.2553D71226C96F97.dll"
$cache = Join-Path $env:LOCALAPPDATA "Unphased/Native/$($runtimeSha256.Substring(0,16))"
$library = if ($env:ATLAS_ORRERY_WHEELS) { Join-Path $env:ATLAS_ORRERY_WHEELS $name } else { Join-Path $cache $name }

function Assert-Digest($File, $Digest) {
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Digest) {
        throw "Unexpected SHA256 for $File"
    }
}

function Get-InputFile($File, $Url, $Digest) {
    if (!(Test-Path -LiteralPath $File)) {
        Invoke-WebRequest $Url -OutFile "$File.part"
        Assert-Digest "$File.part" $Digest
        Move-Item -LiteralPath "$File.part" -Destination $File -Force
    }
    Assert-Digest $File $Digest
}

function New-VulkanRuntime {
    $revision = '6aed50955d934ac36049ba8d002034841633ae02'
    $headers = '673658bc2bd70ec39fc55ebe6bb0173cf6d0a603'
    Get-InputFile source.zip "https://codeload.github.com/gfx-rs/wgpu-native/zip/$revision" 'E0907B6C4474B95BC95DBCF3B717218651F4D850A4C247302EEF0ACCBBD48EC1'
    Get-InputFile headers.zip "https://codeload.github.com/webgpu-native/webgpu-headers/zip/$headers" '9DD36E7D3192566FFE062DFA1EA6D5EC9B7BE964D6BE1A313B35E25584C066C1'
    [IO.Compression.ZipFile]::ExtractToDirectory("$PWD/source.zip","$PWD",$true)
    [IO.Compression.ZipFile]::ExtractToDirectory("$PWD/headers.zip","$PWD",$true)
    $source = "$PWD/wgpu-native-$revision"
    Copy-Item -LiteralPath "$PWD/webgpu-headers-$headers/webgpu.h" -Destination "$source/ffi/webgpu-headers/webgpu.h" -Force
    # Upstream explicitly enables the Windows HAL feature even with no default features.
    $manifest = "$source/Cargo.toml"
    $text = Get-Content -LiteralPath $manifest -Raw
    $patched = $text.Replace('["dx12", "renderdoc"]','["renderdoc"]')
    if ($text -ceq $patched) { throw 'Unexpected Windows HAL configuration' }
    Set-Content -LiteralPath $manifest -Value $patched -NoNewline -Encoding utf8

    # The upstream C ABI aborts the entire host on submit/poll failure.
    # Route errors through the same device callbacks as queue writes, including
    # loss after command recording but before the driver accepts a submission.
    $lib = "$source/src/lib.rs"
    Assert-Digest $lib '8A9F63F022059975FCED8E463474B08B96F05EEA4200F929ACFAF61BF0D503C8'
    $code = [IO.File]::ReadAllText($lib)
    $code = $code.Replace('handle_error_fatal(cause.1, "wgpuQueueSubmit");',
        'handle_error(&queue.as_ref().unwrap().error_sink, cause.1, None, "wgpuQueueSubmit");')
    $code = $code.Replace('handle_error_fatal(cause, "wgpuDevicePoll");',
        'handle_error(&device.as_ref().unwrap().error_sink, cause, None, "wgpuDevicePoll"); false')
    [IO.File]::WriteAllText($lib, $code)
    Assert-Digest $lib '554D1C6456604A533A1A766ACFBDCA4F2123A6FD36381350F31FEBE5906734B1'

    # Borrow the actual Vulkan handles and their dispatch, never a second instance.
    $bridge = @'

// Private Windows x64 ABI. Both dispatchable ash handles are transparent
// pointers. The caller retains the adapter and must never destroy the handles.
#[no_mangle]
pub unsafe extern "C" fn wgpuAdapterGetVulkanBudgetSource(
    adapter: native::WGPUAdapter,
    instance: *mut *mut std::ffi::c_void,
    physical: *mut *mut std::ffi::c_void,
) -> *const std::ffi::c_void {
    let absent = std::ptr::null();
    let Some(a) = adapter.as_ref() else { return absent };
    if instance.is_null() || physical.is_null() { return absent; }
    let Some(vk) = a.context.adapter_as_hal::<hal::api::Vulkan>(a.id) else { return absent };
    let shared = vk.shared_instance();
    // Require Vulkan 1.1 for core memory-properties2 dispatch.
    if shared.instance_api_version() < ((1 << 22) | (1 << 12)) { return absent; }
    *instance = std::mem::transmute(shared.raw_instance().handle());
    *physical = std::mem::transmute(vk.raw_physical_device());
    shared.entry().static_fn().get_instance_proc_addr as *const std::ffi::c_void
}
'@
    [IO.File]::AppendAllText($lib, $bridge.Replace("`r`n", "`n") + "`n", [Text.UTF8Encoding]::new($false))

    Assert-Digest $lib '28746F71A915064F6C4810C8811818A663A0C21FA07F115B208ED0A367527BCB'

    # Private toolchain, no global Rust installation or changes to the user PATH.
    $env:CARGO_HOME = "$PWD/cargo"
    $env:RUSTUP_HOME = "$PWD/rustup"
    $env:RUSTUP_TOOLCHAIN = '1.95.0-x86_64-pc-windows-gnu'
    $tool = "$env:RUSTUP_HOME/toolchains/$env:RUSTUP_TOOLCHAIN"
    Get-InputFile rustup.exe 'https://static.rust-lang.org/rustup/archive/1.29.4/x86_64-pc-windows-msvc/rustup-init.exe' '0DC87B5146CAE6CC2F7DD73BA0C44D5937CDBB50B3937D6A5BB3B9A8F303876B'
    if (!(Test-Path "$tool/bin/cargo.exe")) {
        & ./rustup.exe toolchain install $env:RUSTUP_TOOLCHAIN --profile minimal --no-self-update
        if ($LASTEXITCODE) { throw 'Rust toolchain installation failed' }
    }
    # The Rust GNU linker includes dlltool but requires a matching assembler.
    $packages = @{
        'binutils-2.47-5' = 'A5E6DE675BCD9D47BDB94F555AB6AF9589A4C7DC813AB053C1C9C71F4AA03406'
        'gettext-runtime-1.0-2' = '3EEDF443F19DE20214241DCF82C1791AC5C962DC01538FC2C1E17A02D71D91DE'
        'zlib-1.4-3' = '5B9D8501886814D21A621635C28855737218C21DAC97701A71B66E4AE8CD5E7E'
        'zstd-1.6.0-1' = 'A923BC374CAFD840CC05D7A35CAFE84B3A8623469AFE47C847EBC77509F82D7D'
        'libiconv-1.19.1-1' = '50E915AA36FDBE6C84ACC8954E939275609BA051CDB4EEEFF3884453C28EFDE0'
    }
    foreach ($key in $packages.Keys) {
        $file = "mingw-w64-x86_64-$key-any.pkg.tar.zst"
        Get-InputFile $file "https://repo.msys2.org/mingw/mingw64/$file" $packages[$key]
        $members = if ($key.StartsWith('binutils-')) { 'mingw64/bin/as.exe' } else { 'mingw64/bin/*.dll' }
        & tar.exe -xf $file $members
        if ($LASTEXITCODE) { throw "Cannot extract $file" }
    }
    $clang = 'libclang-18.1.1-py2.py3-none-win_amd64.whl'
    if (!(Test-Path $clang)) {
        & python -m pip download --only-binary=:all: --platform win_amd64 --no-deps --dest . libclang==18.1.1
        if ($LASTEXITCODE) { throw 'Cannot fetch libclang' }
    }
    Assert-Digest $clang '4DD2D3B82FAB35E2BF9CA717D7B63AC990A3519C7E312F19FA8E86DCC712F7FB'
    [IO.Compression.ZipFile]::ExtractToDirectory("$PWD/$clang","$PWD/clang",$true)
    $env:LIBCLANG_PATH = "$PWD/clang/libclang-18.1.1.data/platlib/clang/native"
    $env:PATH = "$tool/bin;$tool/lib/rustlib/x86_64-pc-windows-gnu/bin;$tool/lib/rustlib/x86_64-pc-windows-gnu/bin/self-contained;$PWD/mingw64/bin;$env:PATH"
    $zig = "$WorkDirectory/deps/ziglang/lib".Replace('\','/')
    $env:BINDGEN_EXTRA_CLANG_ARGS = "-nostdinc -I'$zig/include' -I'$zig/libc/include/any-windows-any' -target x86_64-w64-mingw32"
    $env:WGPU_NATIVE_VERSION = 'v29.0.1.1'
    $env:CARGO_PROFILE_RELEASE_STRIP = 'symbols'
    $env:CARGO_PROFILE_RELEASE_CODEGEN_UNITS = '1'
    $env:CARGO_PROFILE_RELEASE_LTO = 'thin'
    $env:CARGO_TARGET_DIR = "$PWD/target"
    $env:CARGO_ENCODED_RUSTFLAGS = @("--remap-path-prefix=$PWD=/build",'-C','link-arg=--no-insert-timestamp','-C','linker-flavor=ld.lld','-C','linker=rust-lld.exe','-C','link-self-contained=yes') -join [char]31
    Push-Location $source
    try {
        & "$tool/bin/cargo.exe" build --locked --release --no-default-features --features vulkan,wgsl
        if ($LASTEXITCODE) { throw 'Vulkan runtime compilation failed' }
    } finally { Pop-Location }
    $output = "$env:CARGO_TARGET_DIR/release/wgpu_native.dll"
    Assert-Digest $output $runtimeSha256
    Copy-Item -LiteralPath $output -Destination $library -Force
}

if (!$env:ATLAS_ORRERY_WHEELS -and !(Test-Path -LiteralPath $library)) {
    $lock = [Threading.Mutex]::new($false,"Local\Unphased-wgpu-$runtimeSha256")
    try {
        try { $null = $lock.WaitOne() } catch [Threading.AbandonedMutexException] {}
        if (!(Test-Path -LiteralPath $library)) {
            $null = New-Item -ItemType Directory -Force -Path $cache
            Push-Location $cache
            try { New-VulkanRuntime } finally { Pop-Location }
        }
    } finally { $lock.ReleaseMutex(); $lock.Dispose() }
}
Assert-Digest $library $runtimeSha256
Copy-Item -LiteralPath $library -Destination $target -Force
Assert-Digest $target $runtimeSha256
