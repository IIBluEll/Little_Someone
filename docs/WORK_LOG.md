# Little Someone 작업 기록

## 2026-12-16 21:50 KST — 방석 휴식, Desktop 연동, 저장·복구

데스크톱 오버레이에 첫 자율 생활을 연결했습니다. 캐릭터가 방석으로 이동해 앉고, 쓰다듬기 뒤에도 휴식이 이어집니다. 방석을 옮기거나 캐릭터를 들어 옮기면 새 위치에서 이동을 계산합니다. 트레이에서 정상 종료한 뒤에는 같은 캐릭터, 방석과 남은 휴식을 복원하도록 했습니다.

### 주요 코드와 구현 이유

- [GameSimulation.cs](../src/LittleSomeone.Core/Simulation/GameSimulation.cs)는 전달받은 시간을 이동, 휴식, 대기 순으로 나눕니다. 이동이 끝나기 전에는 휴식 시간을 차감하지 않고, 휴식 종료 뒤의 초과 시간을 대기에 반영합니다. 이동 구간의 출발점과 소요 시간을 고정해 갱신을 여러 번 나눠도 목적지 도착 시점이 달라지지 않도록 했습니다.
- [GameClock.cs](../src/LittleSomeone.Core/Simulation/GameClock.cs)는 경과 시간과 저장·복귀에 쓰는 마지막 반영 시각을 관리합니다. [GameState.cs](../src/LittleSomeone.Core/State/GameState.cs)와 [ActivityState.cs](../src/LittleSomeone.Core/State/ActivityState.cs)에는 캐릭터와 방석 ID, 위치, 활동 단계와 남은 시간, 날짜별 컨디션을 담습니다. 컨디션을 캐릭터 ID와 현지 날짜로 계산해 같은 날 유지하고, 날짜가 바뀌어도 이미 진행 중인 휴식 시간은 그대로 둡니다.
- [App.xaml.cs](../src/LittleSomeone.Desktop/App.xaml.cs)는 실제 경과 시간을 측정해 Core에 넘기고, 변경된 상태에 맞춰 창을 옮기거나 자세를 갱신합니다. [OverlayWindow.cs](../src/LittleSomeone.Desktop/OverlayWindow.cs)는 기존 클릭과 드래그 판정에 시작·종료 통지를 추가합니다. 창 좌상단을 캐릭터 발밑과 방석 중심으로 변환하고, 손으로 옮기는 동안 화면의 위치를 덮어쓰지 않도록 했습니다.
- [MainWindow.xaml](../src/LittleSomeone.Desktop/MainWindow.xaml)과 [MainWindow.xaml.cs](../src/LittleSomeone.Desktop/MainWindow.xaml.cs)는 서 있는 자세와 앉은 자세를 같은 발 위치에 표시합니다. 클릭 반응은 기존 밝기 효과를 사용하고 교감 시점만 Core에 전달합니다. [FurnitureWindow.xaml](../src/LittleSomeone.Desktop/FurnitureWindow.xaml)과 [FurnitureWindow.xaml.cs](../src/LittleSomeone.Desktop/FurnitureWindow.xaml.cs)는 임시 방석과 사용 지점을 정의하고 기존 배치 편집 및 클릭 통과 방식을 사용합니다.
- [SaveService.cs](../src/LittleSomeone.Desktop/SaveService.cs)는 사용자별 로컬 폴더의 버전 있는 JSON에 상태와 마지막 반영 시각을 함께 기록합니다. 같은 폴더에 쓴 임시 파일을 다시 읽어 확인한 후 기본본을 교체하고 이전 정상본 두 시점을 유지합니다. 기본본이 손상된 경우 사용자가 복구를 선택하면 정상 백업을 불러오고 손상된 파일은 별도 이름으로 보존합니다. 복구할 정상본이 없거나 저장 형식이 호환되지 않으면 새 저장으로 진행하지 않습니다.
- [AGENTS.md](../AGENTS.md)에 이 파일의 끝에 한국 표준시와 주요 코드의 구현 방식·이유를 기록하는 규칙을 추가했습니다. [README.md](../README.md)에서 규칙과 기록을 찾을 수 있으며, 동일한 Git 브랜치를 받는 다른 PC에서도 같은 파일을 사용합니다.

### 이번 구현에서 정한 값과 범위

- 방석 한 개를 기준으로 직선 이동을 사용합니다. 일반 휴식은 35분이고 느긋한 날은 45분, 나른한 날은 40분입니다. 휴식이 끝난 뒤 10분간 대기하면 다시 방석을 찾습니다.
- 정상 종료와 약 3분 간격의 자동 저장을 연결했습니다. 재실행 시 마지막 반영 시각 이후로 현재 이동·휴식·대기를 이어 계산합니다. 긴 공백에 새 활동을 반복 생성하는 규칙과 Windows 절전 전용 처리는 이후 단계에 해당합니다.
- 좌표는 물리 픽셀로 저장하고 재실행할 때 현재 작업 영역에 맞춰 보정합니다. 혼합 DPI와 모니터 배치 변경은 실기 확인이 필요합니다.

### 확인 범위

코드와 변경 내역을 읽어 시간 이월, 드래그 종료 위치, 재실행, 저장 오류 시 분기와 백업 보존 경로를 검토했습니다. 디버깅, 빌드, 테스트, 앱 실행은 수행하지 않았습니다. 실제 창의 클릭 통과, 이동과 자세 전환, 종료·재실행, 손상본의 백업 복구는 Windows에서 확인이 필요합니다.


## 2026-12-16 22:05 KST — 자율 행동 선택, 혼자 놀기, 행동 편집기

캐릭터가 휴식·산책·혼자 놀기 중에서 다음 행동을 선택하게 했습니다. 짧게 관찰하며 조정할 수 있도록 기본 휴식을 **60초**, 산책을 **8초**, 제자리 뛰기를 **5초**, 행동 사이 대기를 **약 3초**로 설정했습니다. 컨디션은 행동 점수에만 반영해 기본 휴식 시간이 날짜나 컨디션에 따라 다시 길어지지 않도록 했습니다.

### 주요 코드와 구현 이유

- [Activities.json](../Content/Activities.json)은 행동별 기본 가중치와 지속 시간의 공통 원본입니다. [ActivityContent.cs](../src/LittleSomeone.Core/Content/ActivityContent.cs)에서 행동 세 종류의 ID와 숫자 범위를 검사하고 동일한 형식으로 읽고 씁니다. [Desktop 프로젝트 설정](../src/LittleSomeone.Desktop/LittleSomeone.Desktop.csproj)은 이 파일을 빌드 결과와 배포본의 콘텐츠 폴더에 복사합니다.
- [BehaviorSelector.cs](../src/LittleSomeone.Core/Behavior/BehaviorSelector.cs)는 가중치 0, 사용할 방석 없음, 산책 공간 부족을 먼저 판정합니다. 가능한 후보는 기본값에 컨디션을 반영하고 직전 완료 행동의 점수를 낮춘 뒤 가중치로 뽑습니다. 후보 계산을 먼저 분리해 편집기를 보는 동안 게임의 난수나 상태가 바뀌지 않도록 했습니다.
- [GameSimulation.cs](../src/LittleSomeone.Core/Simulation/GameSimulation.cs), [ActivityState.cs](../src/LittleSomeone.Core/State/ActivityState.cs), [GameState.cs](../src/LittleSomeone.Core/State/GameState.cs)는 행동 종류와 대기·이동·실행 단계를 따로 저장합니다. 산책 목적지는 시작할 때 한 번 계산하고, 방석까지 이동하는 시간은 휴식 60초에 포함하지 않습니다. 행동이 끝나면 초과 시간을 대기에 반영하고, 선택은 대기가 충분히 지난 시점에 수행합니다. 종료 중 공백은 진행 중인 활동과 대기에 반영합니다.
- [App.xaml.cs](../src/LittleSomeone.Desktop/App.xaml.cs)와 [OverlayWindow.cs](../src/LittleSomeone.Desktop/OverlayWindow.cs)는 현재 화면에서 캐릭터 발이 들어갈 수 있는 작업 영역을 Core에 전달합니다. 산책은 그 안에서 가까운 지점으로 이동하고, 사용자가 캐릭터를 놓으면 산책은 다시 판단하고 휴식과 놀이는 남은 분량을 이어갑니다. [MainWindow.xaml](../src/LittleSomeone.Desktop/MainWindow.xaml)과 [MainWindow.xaml.cs](../src/LittleSomeone.Desktop/MainWindow.xaml.cs)는 혼자 놀 때 제자리 뛰기 효과를 적용하고, 효과가 끝나거나 중단되면 기본 위치로 돌아오도록 합니다.
- [SaveService.cs](../src/LittleSomeone.Desktop/SaveService.cs)는 저장 형식 1의 방석 이동과 휴식을 새 행동 형식으로 변환합니다. 이전 캐릭터와 방석 ID 및 위치를 가져오고, 남은 휴식이 이미 60초 이하면 그 값을 사용하며 길면 60초로 조정합니다. 이를 바탕으로 종료 중 경과 시간을 한 번 반영하고 기존 임시 파일 및 백업 교체 절차로 저장합니다.
- [행동 편집기 화면](../src/LittleSomeone.Editor/ActivityEditorWindow.xaml)과 [편집 처리](../src/LittleSomeone.Editor/ActivityEditorWindow.xaml.cs)는 활동별 가중치와 지속 시간을 수정하고 다시 열 수 있게 합니다. 가상 컨디션, 직전 활동, 방석과 공간 여부를 넣으면 실제 게임과 같은 후보 점수, 확률, 제외 이유를 보여주며 **한 번 뽑기**에서 선택과 지속 시간을 확인할 수 있습니다. 원본이 외부에서 바뀌면 저장 전에 알립니다. 편집기는 활동 JSON만 다루고 게임은 다음 Desktop 빌드에서 수정한 원본을 가져옵니다.

### 확인 범위

프로젝트 참조·콘텐츠 경로, WPF 이벤트 연결, 시간 전환과 저장 형식 변환을 코드 및 변경 내역으로 검토했습니다. 디버깅, 빌드, 테스트, Desktop과 편집기 실행은 수행하지 않았습니다. Windows에서 세 행동의 실제 표현, 저장 형식 1로부터의 재실행, 편집한 값의 Desktop 반영을 확인해야 합니다.


## 2026-12-16 22:24 KST — 기획서 20.1 일상생활 구현

[게임 기획서 20.1](./Little_Someone_게임_기획서_v0.2.md#201-권장-개발-순서)의 자유 배치, 걷기, 가구 사용, 휴식, 혼자 놀기, 수면, 작은 몸짓, 하루 컨디션, 저장·복구를 한 생활 흐름으로 연결했습니다. 기본 휴식은 이전 요청대로 60초를 사용합니다.

### 주요 코드와 구현 이유

- [FurnitureState.cs](../src/LittleSomeone.Core/State/FurnitureState.cs)와 [GameState.cs](../src/LittleSomeone.Core/State/GameState.cs)에 방석·침대·공을 개별 ID, 사용 지점, 크기, 배치·잠금 상태로 담았습니다. [App.xaml.cs](../src/LittleSomeone.Desktop/App.xaml.cs)와 [FurnitureWindow](../src/LittleSomeone.Desktop/FurnitureWindow.xaml.cs)는 기존 투명 창을 가구별로 재사용합니다. 편집 중 잠기지 않은 가구를 드래그하고, 트레이 보관함에서 보관·재배치·75/100/125/150% 크기·위치 잠금을 정합니다. 보관 시 위치를 보존하며 편집을 끄면 배치를 저장합니다.
- [LifeSpace.cs](../src/LittleSomeone.Core/Simulation/LifeSpace.cs)는 목적지까지 가는 직선이 침대 영역을 통과하는지 확인합니다. 통과한다면 작업 영역에서 지나갈 수 있는 침대 바깥 모서리를 찾아 짧은 우회 경로를 사용합니다. [GameSimulation.cs](../src/LittleSomeone.Core/Simulation/GameSimulation.cs)는 가능한 가까운 산책 지점 중 하나를 골라 정해진 경로를 따르고, 사용하는 가구를 옮기거나 보관하면 새 지점이나 대체 자리를 찾습니다. 침대를 사용할 때는 침대 안의 사용 지점까지 이동할 수 있습니다.
- [Activities.json](../Content/Activities.json)에 기본 75초의 낮잠을 추가했습니다. [BehaviorSelector.cs](../src/LittleSomeone.Core/Behavior/BehaviorSelector.cs)와 [GameClock.cs](../src/LittleSomeone.Core/Simulation/GameClock.cs)는 방석·침대·공의 사용 가능 여부와 현재 시각, 컨디션을 행동 점수에 반영합니다. 밤에는 낮잠 점수가 높아지고 나른한 날에는 낮잠이 15초 길어집니다. 호기심이 많은 날의 산책과 의욕적인 날의 놀이는 각각 2초 길어집니다. 이미 시작한 활동은 자정이 지나도 그때 정한 시간을 이어가도록 했습니다.
- [ActivityState.cs](../src/LittleSomeone.Core/State/ActivityState.cs)는 가구까지 가는 이동과 도착 후의 활동 시간을 구분합니다. 휴식 중에는 잠시 가만히 있기, 주변 보기, 발 흔들기, 꾸벅 졸기를 섞습니다. [MainWindow](../src/LittleSomeone.Desktop/MainWindow.xaml.cs)는 이를 자세, 눈꺼풀과 발 움직임으로 표현하고, 낮잠은 누운 자세와 호흡으로 표시합니다. 장난감 공은 사용 중에 창 안에서만 살짝 움직이므로 배치 상태와 저장 위치가 바뀌지 않습니다. 몸짓과 쓰다듬기 반응은 주요 활동을 재시작하지 않습니다.
- [SaveService.cs](../src/LittleSomeone.Desktop/SaveService.cs)는 저장 형식 3에 가구와 진행 중인 경로·활동을 기록합니다. 이전 형식 1·2에서는 캐릭터와 방석, 진행 중이던 상태를 불러오고 침대와 공을 추가합니다. 낮잠 중 재실행하면 실제 지나간 시간을 빼고 이어가며, 침대를 사용할 수 없을 때는 방석이나 현재 위치를 사용합니다. 기존 임시 파일 검사와 정상 백업 교체 경로를 사용합니다.
- [행동 편집기](../src/LittleSomeone.Editor/ActivityEditorWindow.xaml.cs)에는 낮잠, 가구 배치 여부, 밤 여부, 실제 실행 시간을 추가했습니다. 게임과 동일한 후보 계산으로 장소와 시각의 영향을 볼 수 있습니다. 세 가지 행동만 담은 이전 JSON을 읽으면 기존 값을 유지하며 기본 낮잠 항목을 보충합니다.

### 범위와 확인 상태

- 캐릭터가 있는 모니터의 작업 영역을 기준으로 자율 이동합니다. 침대 우회는 현재 기본 가구 구성에 맞춘 단일 장애물 방식이고, 창 가장자리 활동 및 여러 모니터의 자율 이동은 기획서의 환경 대응 단계에 해당합니다.
- 현재 소요 시간은 빠르게 관찰할 수 있는 개발용 설정입니다. 가구와 자세는 기존 WPF 도형을 확장해 표현했습니다.
- 소스와 Git 변경 내역을 읽어 활동 전환, 가구 조작과 우회, 저장 형식 1·2의 변환 경로, 편집기 연결을 검토했습니다. 디버깅, 빌드, 테스트, 앱 실행은 수행하지 않았습니다. 실제 창 조작과 클릭 통과, 몸짓, 기존 저장본 변환 및 낮잠 재개는 Windows에서 확인이 필요합니다.
