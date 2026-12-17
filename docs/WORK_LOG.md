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


## 2026-12-16 22:45 KST — 기획서 20.1 경험과 변화

[게임 기획서 20.1](./Little_Someone_게임_기획서_v0.2.md#201-권장-개발-순서)의 그림·원예, 첫 선물, 취향, 목표, 회상, 오프라인 진행을 연결했습니다. 트레이의 **생활 기록과 선물**에서 크레파스와 씨앗을 건네거나 스스로 발견한 물건, 그림, 식물, 기억을 확인할 수 있습니다.

### 주요 코드와 구현 이유

- [ExperienceState.cs](../src/LittleSomeone.Core/State/ExperienceState.cs)는 물건, 작품, 식물, 경험 사건을 개별 ID로 저장합니다. [HobbyExperience.cs](../src/LittleSomeone.Core/Simulation/HobbyExperience.cs)는 직접 받은 선물과 산책·놀이 중 발견한 물건을 구분하고 첫 선물을 한 번만 남깁니다. 그림은 시작할 때 선택한 크레파스에 연결하고, 회상은 실제로 참조한 물건과 사건을 확인한 후 그 물건의 기록만 표시하도록 했습니다.
- [GameSimulation.cs](../src/LittleSomeone.Core/Simulation/GameSimulation.cs)는 준비된 그림 도구와 사용 가능한 화분을 자율 행동 후보에 연결합니다. [ActivityState.cs](../src/LittleSomeone.Core/State/ActivityState.cs)는 현재 작품·식물 ID와 이번 활동의 실제 작업량을 보존합니다. 그리는 동안에는 선을 긋는 구간만 작품에 더하고, 손을 쉬는 구간에는 활동 시간만 흐릅니다. 원예는 돌본 시간과 심은 뒤 지난 시간을 따로 계산합니다. 개화한 시점과 캐릭터가 다음에 꽃을 본 시점도 따로 기록합니다.
- [BehaviorSelector.cs](../src/LittleSomeone.Core/Behavior/BehaviorSelector.cs)는 실제 작업으로 생긴 취향과 여러 날짜에 걸친 반복 경험, 꽃 그림 목표를 다음 행동의 점수에 반영합니다. 짧은 반복 작업의 보정을 줄이고 선물 횟수 자체로 관심을 높이지 않습니다. 그림 숙련이 쌓이면 새 일반 그림이 색을 채운 모양 그림으로 바뀌고, 처음 본 꽃은 별도의 그림 목표가 됩니다. 완성한 꽃 그림은 보관함에 남습니다.
- [FurnitureState.cs](../src/LittleSomeone.Core/State/FurnitureState.cs)와 [가구 표시](../src/LittleSomeone.Desktop/FurnitureWindow.xaml)는 그림 탁자와 화분을 기존 배치 편집에 연결합니다. [캐릭터 표시](../src/LittleSomeone.Desktop/MainWindow.xaml)는 그림 도구와 물뿌리개를 표현합니다. [App.xaml.cs](../src/LittleSomeone.Desktop/App.xaml.cs)와 [ExperienceWindow](../src/LittleSomeone.Desktop/ExperienceWindow.xaml.cs)는 선물을 건넨 시점에 저장하고, 물건별 출처·그림 진행도·개화·회상을 생활 기록에서 보여줍니다.
- [GameSimulation.cs의 복귀 처리](../src/LittleSomeone.Core/Simulation/GameSimulation.cs)는 5분 이내의 공백을 활동 경계 단위로 이어 계산합니다. 긴 공백은 15분 또는 2시간 구간마다 일부 생활을 진행하고, 3일을 넘는 공백은 저장 당시 진행하던 활동을 먼저 정리한 후 최근 3일 범위를 계산합니다. 식물은 기존 돌봄 조건을 만족하면 시간이 지나 성장합니다. 자동 생활에서 선물 수령이나 작품 전달을 생성하지 않습니다.
- [SaveService.cs](../src/LittleSomeone.Desktop/SaveService.cs)는 저장 형식 4에서 작품·식물·기억의 물건 연결을 검사합니다. 기존 형식 1·2·3의 캐릭터와 가구를 유지하면서 취미 가구와 초기 경험 상태를 추가합니다. [행동 편집기](../src/LittleSomeone.Editor/ActivityEditorWindow.xaml.cs)에서는 그림·원예의 가능 여부와 관심, 노력 중인 꽃 그림 목표를 같은 후보 계산으로 미리 볼 수 있습니다.

### 초기 조정과 확인 상태

- 기존 휴식은 60초입니다. 초기 그림·원예 활동은 각각 22초·18초로 두고, 그림은 실제 작업 42초를 여러 차례에 걸쳐 쌓아 완성합니다. 첫 꽃은 돌봄과 심은 뒤 최소 경과 시간이 모두 충족되면 핍니다. 관심은 의미 있는 작업을 마친 뒤 갱신합니다.
- 소스와 Git 변경 내역에서 물건 ID 연결, 작품 완성, 가구 보관으로 인한 원예 중단, 이전 저장본 변환과 오프라인 시간 경계를 검토했습니다. 디버깅·빌드·테스트·Desktop 및 편집기 실행은 수행하지 않았습니다. 실제 선물과 회상, 화분 및 작품 표시, 종료 후 성장·작업량 복원은 Windows에서 확인이 필요합니다.


## 2026-12-16 23:10 KST — 경험 검증, 꽃 그림 전달, 대화·플레이어 기억·일기

기획서 3단계의 핵심 사례를 실행으로 확인하고, 4단계의 첫 교감 흐름을 생활 기록에 연결했습니다. 완성된 꽃 그림은 생활 기록을 열었을 때 보여 줍니다. 플레이어가 **그림 받기**를 선택한 시점에 전달을 기록하고, **나중에**를 선택하면 저장한 뒤 **다시 보기**로 이어갈 수 있습니다.

### 주요 코드와 구현 이유

- [SocialInteraction.cs](../src/LittleSomeone.Core/Simulation/SocialInteraction.cs)와 [ExperienceState.cs](../src/LittleSomeone.Core/State/ExperienceState.cs)는 작품 완성, 처음 보여 준 시각, 보류, 수령을 나눠 처리합니다. 화면에 제안이 나타나거나 종료 중 작업이 끝난 것만으로 수령 이벤트가 생기지 않게 하고, 이미 받은 그림은 다시 수령할 수 없게 했습니다. 기억과 작품을 원래 도구 ID로 연결해 물건의 출처를 확인합니다.
- [GameSimulation.cs](../src/LittleSomeone.Core/Simulation/GameSimulation.cs)는 교감 결과를 현재 생활 상태에 적용합니다. [SocialState.cs](../src/LittleSomeone.Core/State/SocialState.cs)에는 플레이어가 알려 준 아이 이름, 부를 호칭, 좋아하는 색과 마지막으로 보여 준 대사의 시각을 저장합니다. 말 걸기에서는 현재 쓰는 물건의 ID와 첫 선물 기록을 비교하고, 이미 보여 준 대사는 잠시 반복하지 않습니다. 이름·호칭은 빈칸으로 저장하면 지워지고, 색은 직접 고른 경우에 저장됩니다.
- [HobbyExperience.cs](../src/LittleSomeone.Core/Simulation/HobbyExperience.cs)는 꽃 그림을 완성할 때 당시 기억하는 색을 작품에 반영합니다. 완성된 작품에는 색 자체를 남겨 이후 플레이어의 색 기억이 달라져도 기존 그림이 유지됩니다. 일기는 별도의 대화 이력을 복제하지 않고, 첫 선물·싹과 꽃 발견·작품 완성·수령 등 저장된 사건을 현지 날짜별로 모아 보여줍니다.
- [생활 기록 화면](../src/LittleSomeone.Desktop/ExperienceWindow.xaml)과 [ExperienceWindow.cs](../src/LittleSomeone.Desktop/ExperienceWindow.xaml.cs)는 꽃 그림과 받기·나중에·다시 보기 동작, 교감의 색 선택지, 이름·호칭 입력, 일기 탭을 제공합니다. [App.xaml.cs](../src/LittleSomeone.Desktop/App.xaml.cs)는 플레이어가 띄운 생활 기록 창에서 그림을 제안하고, 명시적으로 선택한 시점에 Core를 갱신한 뒤 저장합니다.
- [SaveService.cs](../src/LittleSomeone.Desktop/SaveService.cs)는 저장 형식 5에 교감 상태를 포함합니다. 1~4 형식의 기존 캐릭터·가구·작품을 읽고, 꽃 그림의 시각 순서와 관련 기억의 물건 연결을 검사합니다. 검증에서는 저장 폴더를 별도로 지정할 수 있게 해 기존 플레이어 기록을 사용하지 않았습니다.

### 확인 결과

- 변경 전에는 같은 종류의 크레파스 두 개 구분, 이전 저장본 복원, 종료 중 그림 완성·개화, 복귀 시각 반복 반영 방지 등을 포함한 11개 항목을 실행해 확인했습니다.
- 변경 후 .NET 9로 [솔루션](../LittleSomeone.sln)의 Core·Desktop·Editor를 빌드했습니다. 경고와 오류는 각각 0개였습니다. 격리한 임시 테스트 프로젝트에서 **40개 검증 항목을 두 차례 통과**했습니다. 저장 형식 1~5, 기존 저장본의 물건·작품 유지, 손상된 기본본의 정상 백업 복구, 미수령·보류·다시 보기·중복 수령 방지, 색 선택·건너뛰기·삭제, 실제 수령 사건에서만 생기는 일기 문장을 확인했습니다.
- WPF 생활 기록 창을 테스트 프로세스에서 생성해 받기·나중에·다시 보기와 색 선택 버튼의 이벤트를 실행했습니다. 실제 Windows 데스크톱에서 시스템 트레이를 마우스로 조작하거나 다른 프로그램의 포커스와 겹쳐 사용하는 검증은 별도입니다.

## 2026-12-17 10:40 KST — 생활 기능, Windows 대응, 콘텐츠 편집기 확장

남은 생활 기능과 콘텐츠 제작 경로를 기존 Core·Desktop·Editor에 연결했습니다. 나중에 만들 픽셀 아트·사운드, 대사와 상호작용을 원본 데이터에 넣어 게임과 편집기에서 사용할 수 있게 했습니다.

- [PersonalLife](../src/LittleSomeone.Core/State/PersonalLife.cs), [GameSimulation](../src/LittleSomeone.Core/Simulation/GameSimulation.cs), [BehaviorSelector](../src/LittleSomeone.Core/Behavior/BehaviorSelector.cs)에 성향, 감정, 휴식과 수면 습관, 활동 제안, 기념일과 취미 결과를 추가했습니다. 독서·음악·게임·만들기는 물건 ID별 누적 진행과 결과를 공유합니다. 시간 조정은 기존의 짧은 리듬과 선택 가능한 느긋한 리듬으로 적용합니다.
- [Desktop 환경](../src/LittleSomeone.Desktop/App.Environment.cs), [LifeSpace](../src/LittleSomeone.Core/Simulation/LifeSpace.cs), [DesktopNative](../src/LittleSomeone.Desktop/DesktopNative.cs)는 화면 모드, 인접 모니터 이동, 금지 영역, 창과 작업표시줄에서 쉬는 지점, 절전과 복귀를 처리합니다. 화면 좌표와 표시 설정은 Windows 프로젝트에서 관리하고 Core에는 이동에 필요한 영역만 전달합니다. 실행 상태 화면에 현재 활동, 행동 후보, 누적 CPU와 메모리를 표시합니다.
- [첫 만남](../src/LittleSomeone.Desktop/FirstMeetingWindow.cs)에서 외형과 호칭을 지정합니다. [생활 기록](../src/LittleSomeone.Desktop/ExperienceWindow.xaml)에서 취미를 제안하고 결과·기념일을 확인할 수 있습니다. 꽃 그림은 캐릭터 표시나 사용자가 허용한 그림 탁자에서도 발견할 수 있으며, 실제 수령 시점에 전달을 남깁니다.
- [SaveService](../src/LittleSomeone.Desktop/SaveService.cs)는 형식 6에 생활 상태와 화면 설정을 보관합니다. 1~5 형식에서 이전 기억과 작품을 읽도록 변환 경로를 유지했습니다. 가져오기와 초기화는 이후에 실패해도 현재 생활을 복구할 수 있도록 교체 전에 저장하고, 가져올 때는 현재 PC의 표시 설정을 사용합니다.
- [LifeContent](../src/LittleSomeone.Core/Content/LifeContent.cs)와 [Life.json](../Content/Life.json)은 조건, 몸짓, 대사와 상호작용, 가구 사용 지점, PNG 프레임과 겹침 이미지, WAV 출력을 정의합니다. [Desktop 표현](../src/LittleSomeone.Desktop/App.Presentation.cs)과 [캐릭터 화면](../src/LittleSomeone.Desktop/MainWindow.xaml.cs)은 등록된 리소스를 읽으며 기존 임시 도형을 사용할 수 있습니다.
- [생활 콘텐츠 편집기](../src/LittleSomeone.Editor/ContentEditorWindow.xaml.cs)에 대사 검색·복제·CSV·검수, 조건과 리소스 편집, 프레임과 사용 지점 미리보기, 동일 시드의 가상 생활 재현과 비교, 검수 상태에 기반한 배포본 내보내기를 연결했습니다. 조건과 리소스의 세부 편집에는 JSON을 사용합니다. [README](../README.md)에 입력 기준과 공개 전 확인 절차를 추가했습니다.

소스와 Git 변경 내역에서 Desktop·Editor 진입점, 콘텐츠 로드와 편집기 저장, 기존 저장 형식 변환과 새 상태의 연결을 검토했습니다. 이번에 디버깅, 빌드, 테스트, 앱 실행과 성능 측정은 수행하지 않았습니다. 클릭 통과와 창 앞뒤 관계, 혼합 DPI·화면 분리·절전, 이전 저장본 복원, 편집 후 게임에서의 반영과 장시간 생활 리듬은 Windows에서 확인해야 합니다. 최종 취미 연출, 리소스와 대사 제작, 사용자 관찰, 공개 빌드와 Steam 배포는 남아 있습니다.

## 2026-12-17 11:06 KST — Windows 실행 검증과 취미 회상 수정

[GameSimulation](../src/LittleSomeone.Core/Simulation/GameSimulation.cs#L569)에서 취미를 이어 하는 동안 최근 사용 물건을 실제로 사용한 물건으로 즉시 변경했습니다. 독서 후 만들기를 하다가 같은 책을 다시 읽고 쉬면 색종이를 먼저 회상하던 문제를 재현했습니다. 수정 후 책을 먼저 회상하며, 책의 최초 사용 시점과 완성 전 사용 횟수는 유지됩니다.

- .NET SDK 9.0.316으로 [솔루션](../LittleSomeone.sln)을 다시 빌드했습니다. 로컬 캐시를 사용하고 온라인 NuGet 감사를 빌드 옵션에서 제외한 결과 경고 0개, 오류 0개였습니다.
- 개인 저장 폴더에서 검증할 기존 파일을 찾지 못해 이전 커밋 `6f40b31`의 Desktop에서 형식 5 저장본을 만들고, 격리 복사본에서 현재 Desktop을 실행했습니다. 캐릭터 ID, 이름·호칭·선호 색, 가구 ID·잠금·크기, 기존 물건·식물·기억과 보류한 꽃 그림을 확인했습니다. 복원된 꽃 그림을 다시 열어 수령할 수 있었고, 형식 1~4의 검증용 저장본 및 형식 5의 변환·재로딩과 손상된 기본본의 백업 복구도 저장 코드로 확인했습니다.
- 실제 Desktop 프로세스에서 시간을 진행해 독서·음악·게임·만들기의 완성과 물건 ID 연결을 검사했습니다. 정상 종료 후 수정본을 다시 실행해 **취미** 탭에 네 가지 결과가 표시되는 것을 확인했습니다. 저장·회상 검증은 35개, 수정본 Desktop 검증 기록은 25개 확인 항목을 통과했습니다.
- 관상 모드의 Win32 클릭 통과 플래그, 바탕화면 모드의 최상위 해제, 집중·가구 숨김·전체 숨김 전환, 숨김 중 생활 시각 진행을 확인했습니다. 별도의 전체 화면 창을 띄워 캐릭터와 가구가 자동으로 숨겨지고, 그 창을 닫은 뒤에도 수동 숨김이 유지되는 것을 확인했습니다.
- 격리한 실제 편집기에서 독서 시간을 70초에서 37초로 수정하고 인사 대사의 본문을 바꿔 검수·저장했습니다. Desktop을 다시 빌드하고 실행해 37초 설정을 읽고, **말 걸기**에서 바뀐 인사 대사가 표시되는 것을 확인했습니다. 두 시험 값은 격리 복사본에만 저장했습니다.

혼합 DPI, 물리 모니터 분리, OS 절전·복귀, 장시간 자원 사용은 이번 검증 범위에 포함하지 않았습니다.
