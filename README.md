# Little Someone

플레이어의 바탕화면에서 작은 디지털 생명체가 스스로 취미를 찾고, 함께한 일을 기억하며 살아가는 Windows용 2D 픽셀 아트 게임입니다.

[게임 기획서 v0.2](docs/Little_Someone_게임_기획서_v0.2.md)

## 개발 상태

.NET 9 솔루션과 기본 WPF 창을 준비한 단계입니다. 캐릭터, 가구, 투명 창과 자율 생활 기능은 아직 구현하지 않았습니다.

## 개발 환경

- Windows 10 또는 11
- .NET 9 SDK
- Visual Studio 2022의 .NET 데스크톱 개발 워크로드

## 시작하기

1. Visual Studio에서 [LittleSomeone.sln](LittleSomeone.sln)을 엽니다.
2. 솔루션 탐색기에서 LittleSomeone.Desktop을 시작 프로젝트로 지정합니다.
3. 실행하면 기본 창이 열리도록 구성되어 있습니다.

## 프로젝트 구성

| 프로젝트 | 대상 프레임워크 | 역할 |
|---|---|---|
| [LittleSomeone.Core](src/LittleSomeone.Core/) | net9.0 | 시간, 행동, 기억 등 화면과 독립적인 게임 로직을 담을 라이브러리 |
| [LittleSomeone.Desktop](src/LittleSomeone.Desktop/) | net9.0-windows | WPF 실행 프로젝트. 창 표시와 입력을 담당하며 Core를 참조합니다. |

## 첫 개발 목표

투명 창에서 캐릭터와 가구를 별도로 표시하고, 빈 영역의 클릭이 아래 프로그램에 전달되는지 확인합니다. 캐릭터와 교감한 뒤에도 기존 작업 창에서 키보드 입력을 이어갈 수 있어야 합니다.
