#!/usr/bin/env python3
"""Restore local VS Code projects using Unity's existing compiler response files.

This prepares code editing only; build the phone app with Unity. The generated
solution, projects and machine-specific VS Code settings are ignored by Git.
"""
import json
import os
from pathlib import Path
import shutil
import sys
import uuid
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parent.parent


def project(name, response):
    lines = response.read_text().splitlines()
    defines = [line[len('-define:'):] for line in lines if line.startswith('-define:')]
    references = [line[len('-r:'):].strip('"') for line in lines if line.startswith('-r:')]
    editor = name.endswith('-Editor')
    tree = ET.Element('Project')
    early = ET.SubElement(tree, 'PropertyGroup')
    ET.SubElement(early, 'BaseIntermediateOutputPath').text = f'Library/VSCode/obj/{name}/'
    ET.SubElement(tree, 'Import', Project='Sdk.props', Sdk='Microsoft.NET.Sdk')
    props = ET.SubElement(tree, 'PropertyGroup')
    for key, value in {
        'TargetFramework': 'netstandard2.1',
        'DisableImplicitFrameworkReferences': 'true',
        'NoStdLib': 'true',
        'EnableDefaultItems': 'false',
        # iOS exports contain IL2CPP tooling DLLs with the same names as the
        # standard libraries. Never resolve references from those build files.
        'AssemblySearchPaths': '{HintPathFromItem}',
        'GenerateAssemblyInfo': 'false',
        'GenerateTargetFrameworkAttribute': 'false',
        'LangVersion': '9.0',
        'DefineConstants': ';'.join(defines),
        'OutputPath': f'Library/VSCode/bin/{name}/',
    }.items():
        ET.SubElement(props, key).text = value
    sources = ET.SubElement(tree, 'ItemGroup')
    for source in sorted((ROOT / 'Assets').rglob('*.cs')):
        relative = source.relative_to(ROOT)
        if ('Editor' in relative.parts) == editor:
            ET.SubElement(sources, 'Compile', Include=relative.as_posix())
    refs = ET.SubElement(tree, 'ItemGroup')
    for reference in references:
        path = Path(reference)
        if editor and path.name in ('Assembly-CSharp.ref.dll', 'Assembly-CSharp.dll'):
            continue
        if not (ROOT / path).is_file():
            raise RuntimeError(f'Missing Unity reference: {path}. Open Unity and reimport first.')
        item = ET.SubElement(refs, 'Reference', Include=path.stem)
        ET.SubElement(item, 'HintPath').text = str(path)
        ET.SubElement(item, 'Private').text = 'false'
    if editor:
        group = ET.SubElement(tree, 'ItemGroup')
        ET.SubElement(group, 'ProjectReference', Include='Assembly-CSharp.csproj')
    ET.SubElement(tree, 'Import', Project='Sdk.targets', Sdk='Microsoft.NET.Sdk')
    ET.indent(tree, space='  ')
    return ET.tostring(tree, encoding='unicode') + '\n'


def main():
    dotnet = shutil.which('dotnet')
    if not dotnet:
        for candidate in (
            Path.home() / 'Library/Application Support/dotnetup/dotnet/dotnet',
            Path.home() / '.dotnet/dotnet',
        ):
            if candidate.is_file():
                dotnet = str(candidate)
                break
    if not dotnet:
        raise RuntimeError('Install the .NET SDK for VS Code first, then run this script again.')
    candidates = list((ROOT / 'Library/Bee/artifacts').glob('*/Assembly-CSharp-Editor.rsp'))
    candidates = [p for p in candidates if p.with_name('Assembly-CSharp.rsp').is_file()]
    if not candidates:
        raise RuntimeError('Unity compiler settings are missing. Open this project in Unity first.')
    editor_response = max(candidates, key=lambda p: p.stat().st_mtime)
    # Validate both projects before writing anything.
    names = ('Assembly-CSharp', 'Assembly-CSharp-Editor')
    projects = [project(name, editor_response.with_name(name + '.rsp')) for name in names]
    settings_path = ROOT / '.vscode/settings.json'
    settings = json.loads(settings_path.read_text()) if settings_path.is_file() else {}
    dotnet_root = str(Path(dotnet).parent)
    # Do not persist this process's temporary Codex/tool directories in the IDE.
    paths = [dotnet_root, '/usr/local/bin', '/usr/bin', '/bin', '/usr/sbin', '/sbin']
    for folder in (Path.home() / '.dotnetup', Path('/opt/homebrew/bin')):
        if folder.is_dir():
            paths.append(str(folder))
    settings.setdefault('dotnet.server.environmentVariables', {}).update({
        'DOTNET_ROOT': dotnet_root,
        'PATH': os.pathsep.join(paths),
    })
    settings['dotnet.defaultSolution'] = 'Run.sln'
    # This setting launches the extension, while PATH above lets its child build
    # hosts find the SDK. Configuring only the extension's runtime is insufficient.
    existing = settings.setdefault('dotnetAcquisitionExtension.existingDotnetPath', [])
    existing[:] = [entry for entry in existing if entry.get('extensionId') != 'ms-dotnettools.csharp']
    existing.append({'extensionId': 'ms-dotnettools.csharp', 'path': dotnet})
    solution = ['Microsoft Visual Studio Solution File, Format Version 12.00', '# Visual Studio Version 17']
    ids = [str(uuid.uuid5(uuid.NAMESPACE_URL, 'unity-vscode/' + name)).upper() for name in names]
    for name, guid in zip(names, ids):
        solution.extend([
            f'Project("{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}") = "{name}", "{name}.csproj", "{{{guid}}}"',
            'EndProject',
        ])
    solution.extend(['Global', '\tGlobalSection(SolutionConfigurationPlatforms) = preSolution', '\t\tDebug|Any CPU = Debug|Any CPU', '\tEndGlobalSection', '\tGlobalSection(ProjectConfigurationPlatforms) = postSolution'])
    for guid in ids:
        solution.extend([f'\t\t{{{guid}}}.Debug|Any CPU.ActiveCfg = Debug|Any CPU', f'\t\t{{{guid}}}.Debug|Any CPU.Build.0 = Debug|Any CPU'])
    solution.extend(['\tEndGlobalSection', 'EndGlobal'])
    for name, content in zip(names, projects):
        (ROOT / (name + '.csproj')).write_text(content)
    (ROOT / 'Run.sln').write_text('\n'.join(solution) + '\n')
    settings_path.parent.mkdir(exist_ok=True)
    settings_path.write_text(json.dumps(settings, ensure_ascii=False, indent=2) + '\n')
    print('Prepared Run.sln, 2 C# projects and local VS Code SDK settings.')
    print('Restart the C# language server or reload the VS Code window to apply.')


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, RuntimeError) as error:
        sys.exit(str(error))
