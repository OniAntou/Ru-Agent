"""Behavioral tests for the Windows release build script."""

from __future__ import annotations

import os
import shutil
import subprocess
from pathlib import Path

import pytest


def _write_stub_commands(
    root: Path, *, gui_publish_exists: bool = True, missing_artifact: str = "",
    missing_runtime: str = "",
) -> None:
    bin_dir = root / "bin"
    bin_dir.mkdir()
    gui_publish = (
        "  mkdir \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\" >nul 2>&1\n"
        "  echo gui > \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\\RuApp.exe\"\n"
        "  echo runtime > \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\\Microsoft.WindowsAppRuntime.dll\"\n"
        "  echo xaml > \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\\Microsoft.UI.Xaml.dll\"\n"
        "  echo dwrite > \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\\DWriteCore.dll\"\n"
        "  echo mrm > \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\\MRM.dll\"\n"
        if gui_publish_exists
        else ""
    )
    # A framework-dependent publish carries the bootstrap shim instead of the
    # runtime, which is the failure the close-out check exists to catch.
    if missing_runtime:
        gui_publish += (
            f'  del /q "%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0'
            f'\\win-x64\\publish\\{missing_runtime}" >nul 2>&1\n'
        )
    omitted_path = {
        "backend": r"backend-dotnet\RuBackend\bin\Release\net10.0\win-x64\publish\RuBackend.exe",
        "runtimeconfig": r"gui-winui3\bin\Release\net10.0-windows10.0.26100.0\win-x64\publish\RuApp.runtimeconfig.json",
    }.get(missing_artifact)
    omit_artifact = (
        f'  del /q "%RU_BUILD_TEST_ROOT%\\{omitted_path}" >nul 2>&1\n'
        if omitted_path else ""
    )
    # The Broker publish tree is deliberately populated as a stale leftover: the
    # build must neither clean, publish nor flatten it any more.
    (bin_dir / "dotnet.cmd").write_text(
        "@echo off\n"
        ">>\"%RU_BUILD_TEST_ROOT%\\dotnet.invocations\" echo %*\n"
        "if /I \"%~1\"==\"publish\" (\n"
        "  mkdir \"%RU_BUILD_TEST_ROOT%\\backend-dotnet\\RuAgent.Broker\\bin\\Release\\net10.0\\win-x64\\publish\" >nul 2>&1\n"
        "  mkdir \"%RU_BUILD_TEST_ROOT%\\backend-dotnet\\RuBackend\\bin\\Release\\net10.0\\win-x64\\publish\" >nul 2>&1\n"
        "  mkdir \"%RU_BUILD_TEST_ROOT%\\backend-dotnet\\RuAgent.Cli\\bin\\Release\\net10.0-windows\\win-x64\\publish\" >nul 2>&1\n"
        "  echo broker > \"%RU_BUILD_TEST_ROOT%\\backend-dotnet\\RuAgent.Broker\\bin\\Release\\net10.0\\win-x64\\publish\\RuAgent.Broker.exe\"\n"
        "  echo backend > \"%RU_BUILD_TEST_ROOT%\\backend-dotnet\\RuBackend\\bin\\Release\\net10.0\\win-x64\\publish\\RuBackend.exe\"\n"
        "  echo cli > \"%RU_BUILD_TEST_ROOT%\\backend-dotnet\\RuAgent.Cli\\bin\\Release\\net10.0-windows\\win-x64\\publish\\RuAgent.Cli.exe\"\n"
        f"{gui_publish}"
        "  echo {\"runtimeOptions\":{\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.0\"}]}} > \"%RU_BUILD_TEST_ROOT%\\gui-winui3\\bin\\Release\\net10.0-windows10.0.26100.0\\win-x64\\publish\\RuApp.runtimeconfig.json\"\n"
        f"{omit_artifact}"
        ")\n"
        "exit /b 0\n",
        encoding="utf-8",
    )
    (bin_dir / "powershell.cmd").write_text(
        "@echo off\n"
        ">>\"%RU_BUILD_TEST_ROOT%\\powershell.invocations\" echo %*\n"
        "exit /b 0\n",
        encoding="utf-8",
    )


def _run_build_script(
    tmp_path: Path,
    *,
    gui_publish_exists: bool = True,
    missing_artifact: str = "",
    missing_xaml: str = "",
    missing_runtime: str = "",
    missing_asset: str = "",
) -> subprocess.CompletedProcess[str]:
    repo_root = Path(__file__).resolve().parents[1]
    build_root = tmp_path / "checkout"
    build_root.mkdir()
    shutil.copy2(repo_root / "build.bat", build_root / "build.bat")
    (build_root / "scripts").mkdir()
    shutil.copy2(
        repo_root / "scripts" / "check_flat_assembly_identities.ps1",
        build_root / "scripts" / "check_flat_assembly_identities.ps1",
    )
    (build_root / "gui-winui3").mkdir()
    (build_root / "gui-winui3" / "RuApp.csproj").write_text("stub\n", encoding="utf-8")
    for relative in ("Assets/AppIcon.ico", "Assets/Fonts/Inter-Variable.ttf", "Assets/Fonts/lucide.ttf"):
        if relative == missing_asset:
            continue
        asset = build_root / "gui-winui3" / relative
        asset.parent.mkdir(parents=True, exist_ok=True)
        asset.write_text(f"staged {relative}\n", encoding="utf-8")
    compiled_xaml = build_root / "gui-winui3/obj/x64/Release/net10.0-windows10.0.26100.0/win-x64"
    for relative in ("App.xbf", "MainWindow.xbf", "Views/ChatView.xbf", "Controls/TerminalActivityCard.xbf"):
        if relative == missing_xaml:
            continue
        artifact = compiled_xaml / relative
        artifact.parent.mkdir(parents=True, exist_ok=True)
        artifact.write_text(f"compiled {relative}\n", encoding="utf-8")
    (build_root / "backend-dotnet" / "RuAgent.Broker").mkdir(parents=True)
    (build_root / "backend-dotnet" / "RuBackend").mkdir(parents=True)
    (build_root / "backend-dotnet" / "RuAgent.Broker" / "RuAgent.Broker.csproj").write_text(
        "stub\n", encoding="utf-8"
    )
    (build_root / "backend-dotnet" / "RuBackend" / "RuBackend.csproj").write_text(
        "stub\n", encoding="utf-8"
    )
    _write_stub_commands(
        tmp_path,
        gui_publish_exists=gui_publish_exists,
        missing_artifact=missing_artifact,
        missing_runtime=missing_runtime,
    )
    env = os.environ.copy()
    env["PATH"] = f"{tmp_path / 'bin'}{os.pathsep}{env['PATH']}"
    env["RU_BUILD_TEST_ROOT"] = str(build_root)
    return subprocess.run(
        ["cmd", "/d", "/c", str(build_root / "build.bat")],
        cwd=build_root,
        env=env,
        text=True,
        capture_output=True,
        check=False,
        timeout=30,
    )


def test_release_build_completes_without_optional_plugins(tmp_path: Path) -> None:
    result = _run_build_script(tmp_path)

    assert result.returncode == 0, result.stdout + result.stderr
    assert "Build complete" in result.stdout
    power_shell_calls = (tmp_path / "checkout" / "powershell.invocations").read_text(encoding="utf-8")
    assert "check_flat_assembly_identities.ps1" in power_shell_calls


def test_publish_order_and_self_contained_gui_flags(tmp_path: Path) -> None:
    result = _run_build_script(tmp_path)

    assert result.returncode == 0, result.stdout + result.stderr
    commands = (tmp_path / "checkout/dotnet.invocations").read_text(encoding="utf-8").splitlines()
    publishes = [command for command in commands if command.startswith("publish ")]
    cli = next(i for i, command in enumerate(publishes) if "RuAgent.Cli.csproj" in command)
    backend = next(i for i, command in enumerate(publishes) if "RuBackend.csproj" in command)
    assert cli < backend
    # The Broker ships as a library: it must not have a publish stage.
    assert not any("RuAgent.Broker.csproj" in command for command in publishes)
    gui = next(command for command in publishes if "RuApp.csproj" in command)
    assert all(flag in gui.split() for flag in (
        "-p:Platform=x64", "-p:RuntimeIdentifier=win-x64", "-p:SelfContained=true",
    ))


@pytest.mark.parametrize("missing_artifact", ["backend", "runtimeconfig"])
def test_missing_runtime_publish_artifact_stops_release_build(
    tmp_path: Path, missing_artifact: str,
) -> None:
    result = _run_build_script(tmp_path, missing_artifact=missing_artifact)
    assert result.returncode != 0
    expected_diagnostic = {
        "backend": "RuBackend.exe was not created.",
        "runtimeconfig": "RuApp.runtimeconfig.json was not created.",
    }[missing_artifact]
    assert expected_diagnostic in result.stdout
    assert not (tmp_path / "checkout/powershell.invocations").exists()


def test_release_copies_x64_compiled_xaml(tmp_path: Path) -> None:
    result = _run_build_script(tmp_path)
    assert result.returncode == 0, result.stdout + result.stderr
    assert "view XAML files." in result.stdout
    publish = tmp_path / "checkout/gui-winui3/bin/Release/net10.0-windows10.0.26100.0/win-x64/publish"
    for relative in ("App.xbf", "MainWindow.xbf", "Views/ChatView.xbf"):
        artifact = publish / relative
        assert artifact.is_file(), f"Missing published XAML: {relative}"
        assert artifact.read_text(encoding="utf-8") == f"compiled {relative}\n"


def test_release_flattens_every_executable_into_one_directory(tmp_path: Path) -> None:
    """A distribution is one directory. Without this stage the published GUI only
    worked from a checkout, because the launcher resolved its siblings by
    repository layout."""
    result = _run_build_script(tmp_path)
    assert result.returncode == 0, result.stdout + result.stderr
    assert "Flattened:" in result.stdout

    publish = tmp_path / "checkout/gui-winui3/bin/Release/net10.0-windows10.0.26100.0/win-x64/publish"
    for executable in (
        "RuApp.exe",
        "RuBackend.exe",
        "RuAgent.Cli.exe",
    ):
        assert (publish / executable).is_file(), f"Missing from the flat layout: {executable}"
    # The Broker is a library now: a stale broker publish tree must never reach
    # the flat layout.
    assert not (publish / "RuAgent.Broker.exe").exists()


def test_flat_layout_stage_does_not_copy_the_destination_into_itself(tmp_path: Path) -> None:
    """xcopy refuses a cyclic copy, so the GUI publish directory must not appear
    among the sources: it already is the destination."""
    result = _run_build_script(tmp_path)

    assert result.returncode == 0, result.stdout + result.stderr
    assert "cyclic copy" not in result.stdout
    assert "cyclic copy" not in result.stderr


def test_flat_layout_checks_assembly_identities_before_copying() -> None:
    repo_root = Path(__file__).resolve().parents[1]
    build_script = (repo_root / "build.bat").read_text(encoding="utf-8")
    identity_script = (repo_root / "scripts" / "check_flat_assembly_identities.ps1").read_text(
        encoding="utf-8"
    )

    assert "check_flat_assembly_identities.ps1" in build_script
    assert build_script.index("check_flat_assembly_identities.ps1") < build_script.index("xcopy /E /I /Y /Q")
    assert "AssemblyName]::GetAssemblyName" in identity_script
    assert "conflicting assembly identities" in identity_script
    assert "flat layout is missing" in build_script


def test_release_reports_the_windows_app_runtime_as_bundled(tmp_path: Path) -> None:
    result = _run_build_script(tmp_path)

    assert result.returncode == 0, result.stdout + result.stderr
    assert "Windows App Runtime bundled" in result.stdout


def test_release_copies_gui_assets_into_the_flat_layout(tmp_path: Path) -> None:
    """dotnet publish does not carry Content files, so without this stage the
    shipped app misses its window icon and bundled font."""
    result = _run_build_script(tmp_path)

    assert result.returncode == 0, result.stdout + result.stderr
    assert "GUI Assets" in result.stdout
    publish = tmp_path / "checkout/gui-winui3/bin/Release/net10.0-windows10.0.26100.0/win-x64/publish"
    for relative in ("Assets/AppIcon.ico", "Assets/Fonts/Inter-Variable.ttf", "Assets/Fonts/lucide.ttf"):
        artifact = publish / relative
        assert artifact.is_file(), f"Missing published asset: {relative}"
        assert artifact.read_text(encoding="utf-8") == f"staged {relative}\n"


def test_release_fails_without_gui_assets(tmp_path: Path) -> None:
    result = _run_build_script(tmp_path, missing_asset="Assets/AppIcon.ico")

    assert result.returncode != 0
    assert "GUI Assets" in result.stdout
    assert "Build complete" not in result.stdout


@pytest.mark.parametrize(
    "missing_runtime",
    ["Microsoft.WindowsAppRuntime.dll", "Microsoft.UI.Xaml.dll", "DWriteCore.dll", "MRM.dll"],
)
def test_framework_dependent_gui_stops_the_release_build(
    tmp_path: Path, missing_runtime: str,
) -> None:
    """These files only appear when WindowsAppSDKSelfContained is in effect. A
    publish without them needs the Windows App Runtime installed on the target
    machine, which is exactly what the release must not require."""
    result = _run_build_script(tmp_path, missing_runtime=missing_runtime)

    assert result.returncode != 0
    assert "would need the Windows App Runtime installed" in result.stdout
    assert "WindowsAppSDKSelfContained" in result.stdout
    assert "Build complete" not in result.stdout


def test_gui_project_ships_the_windows_app_runtime_self_contained() -> None:
    """The build check fails if this property is dropped; this makes the intent
    explicit where someone would look to change it."""
    repo_root = Path(__file__).resolve().parents[1]
    project = (repo_root / "gui-winui3" / "RuApp.csproj").read_text(encoding="utf-8")

    assert "<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>" in project


@pytest.mark.parametrize("missing_xaml", ["App.xbf", "MainWindow.xbf", "Views/ChatView.xbf"])
def test_missing_compiled_xaml_stops_release(tmp_path: Path, missing_xaml: str) -> None:
    result = _run_build_script(tmp_path, missing_xaml=missing_xaml)
    assert result.returncode != 0
    assert "Build complete" not in result.stdout
    assert "was not created" in result.stdout
    assert not (tmp_path / "checkout/powershell.invocations").exists()


def test_missing_gui_publish_fails_the_release_build(tmp_path: Path) -> None:
    result = _run_build_script(tmp_path, gui_publish_exists=False)

    assert result.returncode != 0
    assert "RuApp.exe was not created" in result.stdout
    assert "Build complete" not in result.stdout


def test_start_dev_rejects_debug_fallback_when_release_is_missing(tmp_path: Path) -> None:
    repo_root = Path(__file__).resolve().parents[1]
    script = tmp_path / "start_dev.bat"
    shutil.copy2(repo_root / "start_dev.bat", script)
    debug = (
        tmp_path
        / "gui-winui3"
        / "bin"
        / "Debug"
        / "net10.0-windows10.0.26100.0"
        / "win-x64"
        / "RuApp.exe"
    )
    debug.parent.mkdir(parents=True)
    debug.write_text("debug placeholder\n", encoding="utf-8")

    result = subprocess.run(
        ["cmd", "/d", "/c", str(script)],
        cwd=tmp_path,
        text=True,
        capture_output=True,
        check=False,
    )

    assert result.returncode != 0
    assert "Release publish" in result.stdout
    assert "Debug" not in result.stdout


def test_start_dev_passes_uncorrupted_working_directory_to_launcher(tmp_path: Path) -> None:
    repo_root = Path(__file__).resolve().parents[1]
    script = tmp_path / "start_dev.bat"
    shutil.copy2(repo_root / "start_dev.bat", script)
    release = (
        tmp_path
        / "gui-winui3"
        / "bin"
        / "Release"
        / "net10.0-windows10.0.26100.0"
        / "win-x64"
        / "publish"
    )
    release.mkdir(parents=True)
    (release / "RuApp.exe").write_text("release placeholder\n", encoding="utf-8")
    for project, executable, target_framework in (
        ("RuBackend", "RuBackend.exe", "net10.0"),
        ("RuAgent.Cli", "RuAgent.Cli.exe", "net10.0-windows"),
    ):
        service = (
            tmp_path
            / "backend-dotnet"
            / project
            / "bin"
            / "Release"
            / target_framework
            / "win-x64"
            / "publish"
        )
        service.mkdir(parents=True)
        (service / executable).write_text("service placeholder\n", encoding="utf-8")
    scripts = tmp_path / "scripts"
    scripts.mkdir()
    (scripts / "launch_gui.ps1").write_text(
        "param([string]$ExecutablePath, [string]$WorkingDirectory, "
        "[int]$StartupGracePeriodMilliseconds = 2000)\n"
        "Set-Content -LiteralPath (Join-Path $PSScriptRoot 'launcher-args.txt') "
        "-Value $WorkingDirectory\n"
        "exit 0\n",
        encoding="utf-8",
    )

    result = subprocess.run(
        ["cmd", "/d", "/c", str(script)],
        cwd=tmp_path,
        text=True,
        capture_output=True,
        check=False,
    )

    assert result.returncode == 0, result.stdout + result.stderr
    working_directory = (scripts / "launcher-args.txt").read_text(encoding="utf-8").strip()
    assert '"' not in working_directory, working_directory
    assert Path(working_directory).resolve() == tmp_path.resolve()


def test_start_dev_accepts_a_layout_without_the_worker_publish(tmp_path: Path) -> None:
    """The Worker and Broker executables no longer ship, so the three remaining
    publishes are the whole preflight. This fails if a removed guard is
    reintroduced."""
    repo_root = Path(__file__).resolve().parents[1]
    script = tmp_path / "start_dev.bat"
    shutil.copy2(repo_root / "start_dev.bat", script)
    release = (
        tmp_path
        / "gui-winui3"
        / "bin"
        / "Release"
        / "net10.0-windows10.0.26100.0"
        / "win-x64"
        / "publish"
    )
    release.mkdir(parents=True)
    (release / "RuApp.exe").write_text("release placeholder\n", encoding="utf-8")
    for project, executable, target_framework in (
        ("RuBackend", "RuBackend.exe", "net10.0"),
        ("RuAgent.Cli", "RuAgent.Cli.exe", "net10.0-windows"),
    ):
        service = (
            tmp_path
            / "backend-dotnet"
            / project
            / "bin"
            / "Release"
            / target_framework
            / "win-x64"
            / "publish"
        )
        service.mkdir(parents=True)
        (service / executable).write_text("service placeholder\n", encoding="utf-8")
    scripts = tmp_path / "scripts"
    scripts.mkdir()
    (scripts / "launch_gui.ps1").write_text(
        "param([string]$ExecutablePath, [string]$WorkingDirectory, "
        "[int]$StartupGracePeriodMilliseconds = 2000)\n"
        "Set-Content -LiteralPath (Join-Path $PSScriptRoot 'launcher-args.txt') "
        "-Value $WorkingDirectory\n"
        "exit 0\n",
        encoding="utf-8",
    )

    result = subprocess.run(
        ["cmd", "/d", "/c", str(script)],
        cwd=tmp_path,
        text=True,
        capture_output=True,
        check=False,
    )

    assert result.returncode == 0, result.stdout + result.stderr
    assert (scripts / "launcher-args.txt").is_file()
