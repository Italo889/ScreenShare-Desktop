#pragma once
#include <d3dcompiler.h>
#include <dxgi1_2.h>
#include <array>

// D3D11VA outputs NV12 array slices. Copy to a shader-readable NV12
// texture on the same adapter. CPU codecs still upload three I420 planes.
namespace watch {
using Microsoft::WRL::ComPtr;
struct Display {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<ID3D11RenderTargetView> target;
    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> ps,nvShader;
    ComPtr<ID3D11Texture2D> nvTexture;
    std::array<ComPtr<ID3D11ShaderResourceView>,2> nvViews;
    D3D11_VIEWPORT viewport{};
    UINT nvWidth=0,nvHeight=0;
    ComPtr<ID3D11SamplerState> sampler;
    std::array<ComPtr<ID3D11Texture2D>,3> planes;
    std::array<ComPtr<ID3D11ShaderResourceView>,3> views;
    int width=0,height=0;
    static void check(HRESULT hr){
        if(FAILED(hr))throw std::runtime_error("D3D11 display");
    }
    Display(HWND window,bool eco,ID3D11Device* shared){
        if(shared){
            device=shared;
            device->GetImmediateContext(&context);
        }else check(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context));
        ComPtr<IDXGIDevice> dx;ComPtr<IDXGIAdapter> adapter;ComPtr<IDXGIFactory2> factory;
        check(device.As(&dx));check(dx->GetAdapter(&adapter));check(adapter->GetParent(IID_PPV_ARGS(&factory)));
        DXGI_SWAP_CHAIN_DESC1 desc{};
        desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
        desc.BufferCount=2;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;desc.Scaling=DXGI_SCALING_STRETCH;
        desc.Width=eco?1280:1920;desc.Height=eco?720:1080;
        check(factory->CreateSwapChainForHwnd(device.Get(),window,&desc,nullptr,nullptr,&swap));
        factory->MakeWindowAssociation(window,DXGI_MWA_NO_ALT_ENTER);
        ComPtr<ID3D11Texture2D> back;
        check(swap->GetBuffer(0,IID_PPV_ARGS(&back)));
        check(device->CreateRenderTargetView(back.Get(),nullptr,&target));
        viewport={0,0,float(desc.Width),float(desc.Height),0,1};
        context->RSSetViewports(1,&viewport);
        D3D11_SAMPLER_DESC filter{};
        filter.Filter=D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
        filter.AddressU=filter.AddressV=filter.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;
        filter.MaxLOD=D3D11_FLOAT32_MAX;filter.ComparisonFunc=D3D11_COMPARISON_NEVER;
        check(device->CreateSamplerState(&filter,&sampler));
        const char* shader=R"(
struct Vertex {float4 pos:SV_POSITION;float2 uv:TEXCOORD;};
Vertex vertex(uint id:SV_VertexID){
    Vertex v;
    v.uv=float2((id<<1)&2,id&2);
    v.pos=float4(v.uv*float2(2,-2)+float2(-1,1),0,1);return v;
}
Texture2D yPlane:register(t0);Texture2D uPlane:register(t1);Texture2D vPlane:register(t2);
SamplerState bilinear:register(s0);
float4 pixel(Vertex input):SV_TARGET{
    float y=(yPlane.Sample(bilinear,input.uv).r-16.0/255.0)*1.16438;
    float u=uPlane.Sample(bilinear,input.uv).r-128.0/255.0;
    float v=vPlane.Sample(bilinear,input.uv).r-128.0/255.0;
    return float4(y+1.79274*v,y-.21325*u-.53291*v,y+2.11240*u,1);
}
float4 nvPixel(Vertex input):SV_TARGET{
    float y=(yPlane.Sample(bilinear,input.uv).r-16.0/255.0)*1.16438;
    float2 uv=uPlane.Sample(bilinear,input.uv).rg-128.0/255.0;
    return float4(y+1.79274*uv.y,y-.21325*uv.x-.53291*uv.y,y+2.11240*uv.x,1);
})";
        HMODULE compiler=LoadLibraryExW(L"d3dcompiler_47.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if(!compiler)throw std::runtime_error("D3D compiler");
        auto compile=reinterpret_cast<decltype(&D3DCompile)>(GetProcAddress(compiler,"D3DCompile"));
        ComPtr<ID3DBlob> v,p;
        auto hr=compile?compile(shader,strlen(shader),nullptr,nullptr,nullptr,"vertex","vs_4_0",0,0,&v,nullptr):E_FAIL;
        if(SUCCEEDED(hr))hr=compile(shader,strlen(shader),nullptr,nullptr,nullptr,"pixel","ps_4_0",0,0,&p,nullptr);
        if(SUCCEEDED(hr))hr=device->CreateVertexShader(v->GetBufferPointer(),v->GetBufferSize(),nullptr,&vs);
        if(SUCCEEDED(hr))hr=device->CreatePixelShader(p->GetBufferPointer(),p->GetBufferSize(),nullptr,&ps);
        if(shared&&SUCCEEDED(hr)){
            p.Reset();
            hr=compile(shader,strlen(shader),nullptr,nullptr,nullptr,"nvPixel","ps_4_0",0,0,&p,nullptr);
            if(SUCCEEDED(hr))hr=device->CreatePixelShader(p->GetBufferPointer(),p->GetBufferSize(),nullptr,&nvShader);
        }
        v.Reset();p.Reset();FreeLibrary(compiler);check(hr);
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        context->VSSetShader(vs.Get(),nullptr,0);
        context->PSSetShader(ps.Get(),nullptr,0);
        context->PSSetSamplers(0,1,sampler.GetAddressOf());
    }
    bool draw(const I420BufferInterface& pixels){
        int w=pixels.width(),h=pixels.height();
        if(w!=width||h!=height){
            D3D11_TEXTURE2D_DESC d{};
            d.MipLevels=d.ArraySize=d.SampleDesc.Count=1;
            d.Format=DXGI_FORMAT_R8_UNORM;d.BindFlags=D3D11_BIND_SHADER_RESOURCE;d.Usage=D3D11_USAGE_DEFAULT;
            for(int i=0;i<3;++i){
                d.Width=i?(w+1)/2:w;d.Height=i?(h+1)/2:h;
                check(device->CreateTexture2D(&d,nullptr,planes[i].ReleaseAndGetAddressOf()));
                check(device->CreateShaderResourceView(planes[i].Get(),nullptr,views[i].ReleaseAndGetAddressOf()));
            }
            width=w;height=h;
        }
        if(pixels.StrideY()<w||pixels.StrideU()<(w+1)/2||pixels.StrideV()<(w+1)/2)return false;
        context->UpdateSubresource(planes[0].Get(),0,nullptr,pixels.DataY(),pixels.StrideY(),0);
        context->UpdateSubresource(planes[1].Get(),0,nullptr,pixels.DataU(),pixels.StrideU(),0);
        context->UpdateSubresource(planes[2].Get(),0,nullptr,pixels.DataV(),pixels.StrideV(),0);
        ID3D11ShaderResourceView* resources[]={views[0].Get(),views[1].Get(),views[2].Get()};
        context->PSSetShaderResources(0,3,resources);
        context->PSSetShader(ps.Get(),nullptr,0);
        context->RSSetViewports(1,&viewport);
        return present();
    }
    bool draw(const GpuFrame& frame){
        D3D11_TEXTURE2D_DESC d{};
        frame.texture()->GetDesc(&d);
        if(nvWidth!=d.Width||nvHeight!=d.Height){
            d.ArraySize=1;d.BindFlags=D3D11_BIND_SHADER_RESOURCE;
            d.Usage=D3D11_USAGE_DEFAULT;d.CPUAccessFlags=0;d.MiscFlags=0;
            check(device->CreateTexture2D(&d,nullptr,nvTexture.ReleaseAndGetAddressOf()));
            for(int i=0;i<2;++i){
                D3D11_SHADER_RESOURCE_VIEW_DESC view{};
                view.Format=i?DXGI_FORMAT_R8G8_UNORM:DXGI_FORMAT_R8_UNORM;
                view.ViewDimension=D3D11_SRV_DIMENSION_TEXTURE2D;
                view.Texture2D.MipLevels=1;
                check(device->CreateShaderResourceView(nvTexture.Get(),&view,nvViews[i].ReleaseAndGetAddressOf()));
            }
            nvWidth=d.Width;nvHeight=d.Height;
        }
        context->CopySubresourceRegion(nvTexture.Get(),0,0,0,0,frame.texture(),frame.slice(),nullptr);
        // Clip decoder padding (e.g. 1088 lines for a 1080p frame).
        auto visible=viewport;
        visible.Width*=float(nvWidth)/frame.width();
        visible.Height*=float(nvHeight)/frame.height();
        context->RSSetViewports(1,&visible);
        ID3D11ShaderResourceView* resources[]={nvViews[0].Get(),nvViews[1].Get(),nullptr};
        context->PSSetShaderResources(0,3,resources);
        context->PSSetShader(nvShader.Get(),nullptr,0);
        return present();
    }
    bool present(){
        context->OMSetRenderTargets(1,target.GetAddressOf(),nullptr);
        context->Draw(3,0);
        auto hr=swap->Present(0,DXGI_PRESENT_DO_NOT_WAIT);
        if(hr==DXGI_ERROR_WAS_STILL_DRAWING)return false;
        check(hr);
        return true;
    }
    ~Display(){context->ClearState();context->Flush();}
};
}
