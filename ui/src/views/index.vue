<template>
  <div class="app-container home">
    <el-row :gutter="20">
      <el-col :span="24">
        <h2>小柯後台框架</h2>
        <p class="lead">
          MarkKe 是以 .NET 10 實作的後台管理框架，內建帳號權限、系統管理、系統監控與程式碼產生器，
          可作為網站管理後台、會員中心、CMS、CRM、OA 等應用程式的基礎，也能依需求自行擴充。
        </p>
      </el-col>
    </el-row>

    <el-divider />

    <el-row :gutter="20">
      <el-col :sm="24" :lg="12" class="col-item">
        <h3>後端技術</h3>
        <ul class="tech">
          <li v-for="t in backend" :key="t">{{ t }}</li>
        </ul>
      </el-col>
      <el-col :sm="24" :lg="12" class="col-item">
        <h3>前端技術</h3>
        <ul class="tech">
          <li v-for="t in frontend" :key="t">{{ t }}</li>
        </ul>
      </el-col>
    </el-row>

    <el-divider />

    <h3>功能一覽</h3>
    <el-row :gutter="16">
      <el-col v-for="g in groups" :key="g.title" :xs="24" :sm="12" :lg="8" class="col-item">
        <el-card shadow="never" class="group">
          <template #header>
            <span class="group-title">{{ g.title }}</span>
          </template>
          <ul class="features">
            <li v-for="f in g.items" :key="f.path" v-hasPermi="[f.perm]" @click="go(f.path)">
              <el-icon class="icon"><component :is="f.icon" /></el-icon>
              <span class="name">{{ f.name }}</span>
              <span class="desc">{{ f.desc }}</span>
            </li>
          </ul>
        </el-card>
      </el-col>
    </el-row>

    <p class="credit">
      本專案的功能與前端移植自開源專案 RuoYi-Vue（MIT 授權），原始授權聲明保留於專案根目錄的 LICENSE。
    </p>
  </div>
</template>

<script setup name="Index">
const router = useRouter()

const backend = [
  '.NET 10 / ASP.NET Core',
  'Entity Framework Core 10',
  'JWT 驗證與權限控管',
  'Quartz.NET 排程',
  'Scriban 程式碼產生範本',
  'Swagger（Swashbuckle）',
  'SQLite / MySQL / SQL Server / PostgreSQL',
  '記憶體快取 / Redis'
]

const frontend = ['Vue 3', 'Vue Router', 'Pinia', 'Element Plus', 'Axios', 'Sass', 'Vite']

// 每一項依登入者的權限顯示（v-hasPermi），點擊直接前往對應頁面
const groups = [
  {
    title: '系統管理',
    items: [
      { name: '使用者管理', desc: '帳號、部門、職位與角色', path: '/system/user', perm: 'system:user:list', icon: 'User' },
      { name: '角色管理', desc: '角色權限與資料範圍', path: '/system/role', perm: 'system:role:list', icon: 'Avatar' },
      { name: '選單管理', desc: '選單與按鈕權限', path: '/system/menu', perm: 'system:menu:list', icon: 'Menu' },
      { name: '部門管理', desc: '組織架構（樹狀）', path: '/system/dept', perm: 'system:dept:list', icon: 'OfficeBuilding' },
      { name: '職位管理', desc: '使用者職位', path: '/system/post', perm: 'system:post:list', icon: 'Postcard' },
      { name: '字典管理', desc: '共用的選項資料', path: '/system/dict', perm: 'system:dict:list', icon: 'Collection' },
      { name: '參數設定', desc: '驗證碼、註冊等系統參數', path: '/system/config', perm: 'system:config:list', icon: 'Setting' },
      { name: '通知公告', desc: '系統通知與公告', path: '/system/notice', perm: 'system:notice:list', icon: 'Bell' },
      { name: '操作日誌', desc: '誰在何時做了什麼', path: '/system/log/operlog', perm: 'monitor:operlog:list', icon: 'Document' },
      { name: '登入紀錄', desc: '登入成功與失敗紀錄', path: '/system/log/logininfor', perm: 'monitor:logininfor:list', icon: 'Key' }
    ]
  },
  {
    title: '系統監控',
    items: [
      { name: '線上使用者', desc: '目前登入的使用者', path: '/monitor/online', perm: 'monitor:online:list', icon: 'Connection' },
      { name: '排程任務', desc: '排程工作與執行紀錄', path: '/monitor/job', perm: 'monitor:job:list', icon: 'Timer' },
      { name: '伺服器監控', desc: '主機與 .NET 程序的 CPU、記憶體', path: '/monitor/server', perm: 'monitor:server:list', icon: 'Cpu' },
      { name: '快取監控', desc: '記憶體快取或 Redis 狀態', path: '/monitor/cache', perm: 'monitor:cache:list', icon: 'Coin' },
      { name: '快取列表', desc: '檢視與清除快取', path: '/monitor/cacheList', perm: 'monitor:cache:list', icon: 'List' },
      { name: '健康狀態', desc: '資料庫與快取是否正常', path: '/monitor/health', perm: 'monitor:health:list', icon: 'FirstAidKit' }
    ]
  },
  {
    title: '系統工具',
    items: [
      { name: '表單建置器', desc: '拖拉產生表單', path: '/tool/build', perm: 'tool:build:list', icon: 'EditPen' },
      { name: '程式碼產生', desc: '單表、樹表、主子表', path: '/tool/gen', perm: 'tool:gen:list', icon: 'Operation' },
      { name: '系統介面', desc: 'Swagger API 文件', path: '/tool/swagger', perm: 'tool:swagger:list', icon: 'Tickets' }
    ]
  }
]

function go(path) {
  router.push(path)
}
</script>

<style scoped lang="scss">
.home {
  font-family: "open sans", "Helvetica Neue", Helvetica, Arial, sans-serif;
  font-size: 13px;
  color: #676a6c;
  overflow-x: hidden;

  h2 {
    margin-top: 10px;
    font-size: 26px;
    font-weight: 100;
  }

  h3 {
    margin: 0 0 12px;
    font-size: 16px;
    font-weight: 600;
  }

  .lead {
    margin-top: 10px;
    font-size: 14px;
    line-height: 1.8;
  }

  .col-item {
    margin-bottom: 16px;
  }

  ul {
    padding: 0;
    margin: 0;
    list-style-type: none;
  }

  .tech li {
    display: inline-block;
    margin: 0 8px 8px 0;
    padding: 4px 12px;
    border-radius: 14px;
    background: #f2f6fc;
    color: #409eff;
  }

  .group-title {
    font-weight: 600;
  }

  .features li {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 8px 6px;
    border-radius: 4px;
    cursor: pointer;

    &:hover {
      background: #f5f7fa;
    }

    .icon {
      font-size: 16px;
      color: #409eff;
    }

    .name {
      flex: none;
      min-width: 80px;
      font-weight: 600;
      color: #303133;
    }

    .desc {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      color: #909399;
    }
  }

  .credit {
    margin-top: 8px;
    font-size: 12px;
    color: #909399;
  }
}
</style>
