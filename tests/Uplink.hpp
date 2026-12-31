#pragma once
// Test-only bridge. SDP from the two in-process peers is the sole input.
// Bind to a local interface and accept *only* the two negotiated UDP ports.
// No other application's sockets, adapters or routes are touched.
struct TestUplink {
    SOCKET fd=INVALID_SOCKET;
    sockaddr_in sender{},receiver{};
    std::thread pump;
    std::atomic<bool> stop{false};
    std::atomic<int64_t> start{0};
    int warm=0,limit=0;
    struct Packet {std::string payload;int size;};
    ~TestUplink(){
        stop=true;
        if(pump.joinable())pump.join();
        if(fd!=INVALID_SOCKET)closesocket(fd);
    }
    static std::string strip(const std::string& s){
        std::istringstream input(s);
        std::string result,line;
        while(std::getline(input,line)){
            if(line.starts_with("a=candidate:")||line.starts_with("a=end-of-candidates"))continue;
            result+=line+"\n";
        }
        return result;
    }
    static std::vector<sockaddr_in> endpoints(const std::string& s){
        std::vector<sockaddr_in> result;
        std::istringstream input(s);
        std::string line;
        while(std::getline(input,line)){
            if(!line.starts_with("a=candidate:"))continue;
            std::istringstream fields(line);
            std::string foundation,proto,priority,ip,typ,type;
            int component,port;
            if(!(fields>>foundation>>component>>proto>>priority>>ip>>port>>typ>>type))continue;
            if(component!=1||proto!="udp"||type!="host"||port<=0||port>65535)continue;
            sockaddr_in ep{};ep.sin_family=AF_INET;ep.sin_port=htons((unsigned short)port);
            if(InetPtonA(AF_INET,ip.c_str(),&ep.sin_addr)==1&&ep.sin_addr.s_addr!=INADDR_ANY)
                result.push_back(ep);
        }
        return result;
    }
    std::string redirect(const std::string& offer,const std::string& answer){
        for(auto a:endpoints(offer))for(auto b:endpoints(answer)){
            if(a.sin_addr.s_addr!=b.sin_addr.s_addr||a.sin_port==b.sin_port)continue;
            auto local=a;local.sin_port=0;
            fd=socket(AF_INET,SOCK_DGRAM,IPPROTO_UDP);
            if(fd==INVALID_SOCKET)throw std::runtime_error("Test socket");
            if(::bind(fd,(sockaddr*)&local,sizeof(local))){
                closesocket(fd);fd=INVALID_SOCKET;continue;
            }
            int size=sizeof(local);
            char ip[32]{};
            if(getsockname(fd,(sockaddr*)&local,&size)||!InetNtopA(AF_INET,&local.sin_addr,ip,sizeof(ip)))
                throw std::runtime_error("Test endpoint");
            sender=a;receiver=b;
            std::string sdp=strip(answer);
            size_t first=sdp.find("m=audio ");
            if(first==std::string::npos)throw std::runtime_error("No BUNDLE");
            size_t end=sdp.find("\nm=",first);
            sdp.insert(end==std::string::npos?sdp.size():end+1,
                std::string("a=candidate:1 1 udp 2130706431 ")+ip+" "+std::to_string(ntohs(local.sin_port))+
                " typ host\r\na=end-of-candidates\r\n");
            pump=std::thread([this]{run();});
            return sdp;
        }
        throw std::runtime_error("No common local endpoint");
    }
    void run(){
        std::deque<Packet> queue;
        int pending=0,credit=0,peak=0;
        int64_t bytes=0,drops=0,packets=0,errors=0;
        int64_t last=TimeMicros(),report=last;
        bool limited=false;
        auto sendTo=[&](const char* data,int len,sockaddr_in& to){
            if(sendto(fd,data,len,0,(sockaddr*)&to,sizeof(to))!=len){++errors;return;}
            if(&to==&receiver)bytes+=len+28;
        };
        while(!stop){
            fd_set fds;FD_ZERO(&fds);FD_SET(fd,&fds);
            timeval tv{0,queue.empty()?5000L:1000L};
            int ready=select(0,&fds,nullptr,nullptr,&tv);
            if(ready<0){fprintf(stderr,"UPLINK socket error\n");return;}
            auto now=TimeMicros();
            if(!start&&packets>30){start=now;report=now;}
            int64_t elapsed=start?(now-start)/1000:0;
            bool cap=elapsed>=warm*1000&&elapsed<(warm+limit)*1000;
            if(cap!=limited){
                fprintf(stderr,"EDGE %lld %s\n",(long long)elapsed,cap?"cap":"open");
                limited=cap;credit=0;last=now;
            }
            // 8,000,000 bits/s = one byte/us, headers included. Allow up to
            // 20ms timer granularity and at most 100ms of FIFO buffering.
            credit=(int)std::min<int64_t>(20000,credit+now-last);last=now;
            if(ready>0){
                char buf[4096];sockaddr_in from{};int len=sizeof(from);
                int n=recvfrom(fd,buf,sizeof(buf),0,(sockaddr*)&from,&len);
                if(n>0&&from.sin_addr.s_addr==sender.sin_addr.s_addr){
                    if(from.sin_port==receiver.sin_port)sendTo(buf,n,sender);
                    else if(from.sin_port==sender.sin_port){
                        ++packets;
                        if(limited&&pending+n+28>100000)++drops;
                        else{
                            queue.push_back({std::string(buf,n),n+28});
                            pending+=n+28;peak=std::max(peak,pending);
                        }
                    }
                }
            }
            while(!queue.empty()&&(!limited||credit>=queue.front().size)){
                auto& p=queue.front();
                sendTo(p.payload.data(),p.size-28,receiver);
                pending-=p.size;if(limited)credit-=p.size;
                queue.pop_front();
            }
            if(start&&now-report>=250000){
                fprintf(stderr,"WIRE %lld %lld %lld %lld %d %lld\n",(long long)elapsed,
                        (long long)bytes,(long long)packets,(long long)drops,peak,(long long)errors);
                report=now;peak=pending;
            }
        }
    }
};
